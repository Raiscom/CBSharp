using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace CBSharp;

internal static class SelectionReader
{
    internal enum Status { Ready, Empty, Unavailable, Password, Changed, TooLong, Unsupported }
    internal readonly record struct Result(Status State, string? Text = null, PasswordTarget? Field = null, bool Copied = false);

    internal static Result Validate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new(Status.Empty);
        if (text.Length > Clip.BodyLimit) return new(Status.TooLong);
        if (text.Contains('\0')) return new(Status.Unavailable);
        return new(Status.Ready, text);
    }

    // Only read the selected range of the foreground control. UIA can stall in
    // other apps, so keep its calls off the dispatcher and bound concurrent work.
    private static int reading;
    internal static async Task<Result> CaptureAsync(PasteTarget target, Shortcut key, bool retry = false, bool explicitCopy = false)
    {
        if (target.Window == IntPtr.Zero || target != PasteTarget.Capture()) return new(Status.Changed);
        if (target.IsPasswordEdit) return new(Status.Password, Field: new PasswordTarget(target, 0, []));
        if (Interlocked.Exchange(ref reading, 1) != 0) return new(Status.Unavailable);
        var task = Task.Run(() =>
        {
            try { return ReadRange(target); }
            finally { Interlocked.Exchange(ref reading, 0); }
        });
        if (await Task.WhenAny(task, Task.Delay(retry ? 1200 : 160)) != task) return new(Status.Unavailable);
        var result = await task;
        if (target != PasteTarget.Capture()) return new(Status.Changed);
        if (!explicitCopy || result.State != Status.Unsupported) return result;
        // Never send Ctrl+C to a terminal. In other apps copy only when the
        // focused element did not expose a selection pattern.
        if (target.IsTerminal) return new(Status.Unavailable);
        for (int i = 0; i < 80 && PasteTarget.IsDown(key); i++) await Task.Delay(12);
        if (PasteTarget.IsDown(key) || !await target.WaitForFocus()) return new(Status.Changed);
        uint before = WindowsClipboard.GetClipboardSequenceNumber();
        if (before == 0 || target.CopySelection() != PasteTarget.InputResult.Sent) return new(Status.Unavailable);
        for (int i = 0; i < 35; i++)
        {
            await Task.Delay(16);
            if (PasteTarget.Capture() != target) return new(Status.Changed);
            var sequence = WindowsClipboard.GetClipboardSequenceNumber();
            if (sequence == before) continue;
            var owner = WindowsClipboard.GetClipboardOwner();
            if (owner == IntPtr.Zero) continue;
            GetWindowThreadProcessId(owner, out uint pid);
            if (!FreshCopy(before, sequence, pid, target.ProcessId)) return new(Status.Changed);
            try
            {
                string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (owner != WindowsClipboard.GetClipboardOwner() || sequence != WindowsClipboard.GetClipboardSequenceNumber()
                    || PasteTarget.Capture() != target) return new(Status.Changed);
                return Validate(text) with { Copied = true };
            }
            catch (ExternalException) { }
        }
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
