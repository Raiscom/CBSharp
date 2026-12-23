using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace CBSharp;

internal static class SelectionReader
{
    internal enum Status { Ready, Empty, Unavailable, Password, Changed, TooLong, Unsupported }
    internal readonly record struct Result(Status State, string? Text = null, PasswordTarget? Field = null, bool Copied = false, bool Line = false);

    internal static Result Validate(string? text)
    {
        // Selecting a whole paragraph usually adds a line break that is not part of the value.
        text = text?.TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(text)) return new(Status.Empty);
        if (text.Length > Clip.BodyLimit) return new(Status.TooLong);
        if (text.Contains('\0')) return new(Status.Unavailable);
        return new(Status.Ready, text);
    }

    // Only read the selected range of the foreground control. UIA can stall in
    // other apps, so keep its calls off the dispatcher and bound concurrent work.
    private static int reading;
    internal static async Task<Result> CaptureAsync(PasteTarget target, Shortcut key, bool retry = false)
    {
        if (target.Window == IntPtr.Zero || target != PasteTarget.Capture()) return new(Status.Changed);
        if (target.IsPasswordEdit) return new(Status.Password, Field: new PasswordTarget(target, 0, []));
        // The first request may still wait for a slow program.
        for (int i = 0; Interlocked.Exchange(ref reading, 1) != 0; i++)
        {
            if (!retry || i == 60) return new(Status.Unavailable);
            await Task.Delay(16);
        }
        var task = Task.Run(() =>
        {
            try { return ReadRange(target); }
            finally { Interlocked.Exchange(ref reading, 0); }
        });
        if (await Task.WhenAny(task, Task.Delay(retry ? 1200 : 160)) != task) return new(Status.Unavailable);
        var result = await task;
        return target == PasteTarget.Capture() ? result : new(Status.Changed);
    }

    // Null: no answer yet. Asks the window itself, because the wheel already has the focus.
    internal static async Task<bool?> NoticeAsync(PasteTarget target)
    {
        if (!target.IsBrowser) return false;
        if (Interlocked.Exchange(ref reading, 1) != 0) return null;
        var task = Task.Run(bool? () =>
        {
            try
            {
                var page = AutomationElement.FromHandle(target.Window).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
                if (page == null || !page.TryGetCurrentPattern(TextPattern.Pattern, out var pattern)) return null;
                return ((TextPattern)pattern).GetSelection().Any(range => !string.IsNullOrWhiteSpace(range.GetText(200)));
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or ExternalException
                or ArgumentException or NotSupportedException or UnauthorizedAccessException) { return null; }
            finally { Interlocked.Exchange(ref reading, 0); }
        });
        return await Task.WhenAny(task, Task.Delay(1200)) == task ? await task : null;
    }

    // Runs only when the user asks to save or use the selection of a program that did not expose it.
    // Asking such a program again can take seconds in a long document, a copy is immediate.
    // Password fields do not allow copying. The previous clipboard content is put back afterwards.
    internal static async Task<Result> CopyAsync(PasteTarget target, Shortcut key, IntPtr owner, int limit)
    {
        if (!await target.WaitForFocus(control: true)) return new(Status.Changed);
        if (target.IsPasswordEdit) return new(Status.Password);
        // Ctrl+C interrupts the running command in a terminal.
        if (target.IsTerminal) return await CaptureAsync(target, key, retry: true);
        for (int i = 0; i < 80 && PasteTarget.IsDown(key); i++) await Task.Delay(12);
        if (PasteTarget.IsDown(key) || !await target.WaitForFocus(control: true)) return new(Status.Changed);
        if (await WindowsClipboard.SaveAsync(owner) is not { } saved) return new(Status.Unavailable);
        if (PasteTarget.Capture() != target) return new(Status.Changed);
        uint before = WindowsClipboard.GetClipboardSequenceNumber();
        if (before == 0 || target.CopySelection() != PasteTarget.InputResult.Sent) return new(Status.Unavailable);
        uint last = before;
        for (long start = Environment.TickCount64; Environment.TickCount64 - start < limit;)
        {
            await Task.Delay(16);
            if (PasteTarget.Capture() != target) return new(Status.Changed);
            var sequence = WindowsClipboard.GetClipboardSequenceNumber();
            // Many programs fill the clipboard in several steps. Read it once it has settled.
            if (sequence == before || sequence != last) { last = sequence; continue; }
            var source = WindowsClipboard.GetClipboardOwner();
            if (source == IntPtr.Zero) continue;
            GetWindowThreadProcessId(source, out uint pid);
            if (!FreshCopy(before, sequence, pid, target.ProcessId)) return new(Status.Changed);
            try
            {
                string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (PasteTarget.Capture() != target) return new(Status.Changed);
                if (source != WindowsClipboard.GetClipboardOwner() || sequence != WindowsClipboard.GetClipboardSequenceNumber()) continue;
                bool line = await WindowsClipboard.IsLineCopy(owner);
                await WindowsClipboard.RestoreAsync(owner, saved, sequence);
                return Validate(text) with { Copied = true, Line = line };
            }
            catch (ExternalException) { }
        }
        // The copy arrived but could not be read.
        if (last != before) await WindowsClipboard.RestoreAsync(owner, saved, last);
        return new(Status.Empty);
    }

    internal static bool FreshCopy(uint previous, uint current, uint owner, uint source) =>
        previous != 0 && current != 0 && current != previous && owner != 0 && owner == source;

    private static Result ReadRange(PasteTarget target)
    {
        try
        {
            if (PasteTarget.Capture() != target) return new(Status.Changed);
            var focused = AutomationElement.FocusedElement;
            if (focused == null || target != PasteTarget.Capture()) return new(Status.Unavailable);
            if (focused.Current.IsPassword)
            {
                var ids = focused.GetRuntimeId();
                return new(Status.Password, Field: ids.Length == 0 ? null : new PasswordTarget(target, focused.Current.ProcessId, ids));
            }
            if (!focused.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) ||
                ((TextPattern)pattern).SupportedTextSelection == SupportedTextSelection.None)
                return new(Status.Unsupported);
            var ranges = ((TextPattern)pattern).GetSelection();
            if (ranges.Length != 1) return new(ranges.Length == 0 ? Status.Empty : Status.Unavailable);
            if (PasteTarget.Capture() != target || !Automation.Compare(focused, AutomationElement.FocusedElement) || focused.Current.IsPassword)
                return new(Status.Changed);
            var value = ranges[0].GetText(Clip.BodyLimit + 1);
            return Validate(value);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or ExternalException
            or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            return new(Status.Unavailable);
        }
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
}
