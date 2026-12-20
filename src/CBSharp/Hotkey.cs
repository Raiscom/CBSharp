using System;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace CBSharp;

internal sealed class Hotkey : IDisposable
{
    private readonly HwndSource source;
    private readonly Action pressed;
    private int current = 0x411;
    internal Shortcut? Active { get; private set; }

    internal Hotkey(IntPtr hwnd, Action pressed)
    {
        source = HwndSource.FromHwnd(hwnd)!;
        this.pressed = pressed;
        source.AddHook(Receive);
    }

    internal bool TryChange(Shortcut shortcut, Func<bool> commit)
    {
        if (!shortcut.IsValid) return false;
        if (shortcut == Active) return commit();

        // Keep the previous binding active until both registration and persistence succeed.
        int next = current == 0x411 ? 0x412 : 0x411;
        if (!RegisterHotKey(source.Handle, next, (uint)shortcut.Modifiers | 0x4000,
            (uint)KeyInterop.VirtualKeyFromKey(shortcut.Key))) return false;
        try
        {
            if (!commit()) return false;
            if (Active != null) UnregisterHotKey(source.Handle, current);
            Active = shortcut;
            current = next;
            return true;
        }
        finally
        {
            if (current != next) UnregisterHotKey(source.Handle, next);
        }
    }

    private IntPtr Receive(IntPtr hwnd, int message, IntPtr id, IntPtr args, ref bool handled)
    {
        if (message == 0x0312 && (int)id == current && Active != null)
        {
            handled = true;
            pressed();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (!source.IsDisposed)
        {
            if (Active != null) UnregisterHotKey(source.Handle, current);
            source.RemoveHook(Receive);
        }
        Active = null;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
