using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace CBSharp;

// Bind insertion to the password control identified before the picker took focus.
// If a control cannot be verified there is deliberately no clipboard fallback.
internal sealed record PasswordTarget(PasteTarget Target, int Provider, int[] RuntimeId)
{
    private bool StillFocused()
    {
        if (Target.Window == IntPtr.Zero || Target.IsTerminal || PasteTarget.Capture() != Target) return false;
        if (Provider == 0) return Target.IsPasswordEdit;
        try
        {
            var active = AutomationElement.FocusedElement;
            return active != null && active.Current.IsPassword && active.Current.ProcessId == Provider &&
                RuntimeId.Length > 0 && RuntimeId.AsSpan().SequenceEqual(active.GetRuntimeId());
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or ExternalException
            or ArgumentException or NotSupportedException or UnauthorizedAccessException) { return false; }
    }

    internal async Task<bool> InsertAsync(VaultStore store, Guid id)
    {
        if (Target.Window == IntPtr.Zero || Target.IsTerminal) return false;
        Target.Restore();
        if (!await Target.WaitForFocus()) return false;
        var check = Task.Run(StillFocused);
        if (await Task.WhenAny(check, Task.Delay(600)) != check || !await check) return false;
        var outcome = PasteTarget.InputResult.Blocked;
        store.Use(id, bytes => outcome = Target.TypeSecret(bytes));
        return outcome == PasteTarget.InputResult.Sent;
    }
}
