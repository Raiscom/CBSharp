using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;

namespace CBSharp;

internal readonly record struct PasteTarget(IntPtr Window, IntPtr Focus, uint ProcessId)
{
    internal static PasteTarget Capture()
    {
        var window = GetForegroundWindow();
        uint thread = GetWindowThreadProcessId(window, out var process);
        var info = new ThreadInfo { Size = Marshal.SizeOf<ThreadInfo>() };
        if (window == IntPtr.Zero || thread == 0 || process == Environment.ProcessId
            || !GetGUIThreadInfo(thread, ref info) || info.Active != window || info.Focus == IntPtr.Zero)
            return default;
        return new(window, info.Focus, process);
    }

    internal void Restore()
    {
        if (Window != IntPtr.Zero && GetWindowThreadProcessId(Window, out uint pid) != 0 && pid == ProcessId)
            SetForegroundWindow(Window);
    }

    // The program name comes from Windows. A page or program chooses its own window title.
    internal string? Describe()
    {
        try
        {
            using var process = Process.GetProcessById((int)ProcessId);
            var buffer = new StringBuilder(200);
            GetWindowText(Window, buffer, buffer.Capacity);
            string title = buffer.ToString().Trim();
            if (title.Length > 60) title = title[..(char.IsHighSurrogate(title[58]) ? 58 : 59)] + "…";
            return title.Length == 0 ? process.ProcessName : $"{process.ProcessName} — «{title}»";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }
    }

    private static string ClassName(IntPtr hwnd)
    {
        var buffer = new StringBuilder(160);
        GetClassName(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    internal bool IsTerminal => ClassName(Window) is "ConsoleWindowClass" or "CASCADIA_HOSTING_WINDOW_CLASS"
        or "PuTTY" or "mintty" or "VirtualConsoleClass" or "ConEmu" or "WezTermGui";

    // Chrome, Edge, Firefox and programs built on Chromium, such as Claude or Discord.
    internal bool IsBrowser => ClassName(Window) is var name && (name.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal) || name == "MozillaWindowClass");

    internal bool IsPasswordEdit
    {
        get
        {
            string name = ClassName(Focus);
            return (name.Equals("Edit", StringComparison.OrdinalIgnoreCase) || name.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase)) && (GetWindowLong(Focus, -16) & 0x20) != 0;
        }
    }

    // Ctrl may still be held after Ctrl+click. The closing key-up is always sent, so Ctrl never gets stuck.
    internal InputResult CopySelection() => Send([Key(0x11), Key(0x43), Key(0x43, true), Key(0x11, true)], control: true);

    internal static bool IsDown(Shortcut shortcut) => Down(KeyInterop.VirtualKeyFromKey(shortcut.Key));

    internal async Task<bool> WaitForFocus(bool control = false)
    {
        if (Window == IntPtr.Zero || Focus == IntPtr.Zero) return false;
        for (int i = 0; i < 80; i++)
        {
            await Task.Delay(12);
            IntPtr actual = GetForegroundWindow();
            if (actual != Window)
            {
                // Windows and the other program need a moment to pass the focus.
                if (i < 15 && (actual == IntPtr.Zero || Owned(actual))) continue;
                return false;
            }
            if (KeysHeld(control)) continue;
            var actualTarget = Capture();
            if (actualTarget == this) return true;
            if (i >= 15) return false;
        }
        return false;
    }

    // Native edit controls accept literal text, preserving the clipboard and the undo stack.
    internal enum EditResult { Unsupported, Done, Rejected }

    internal EditResult TryReplaceSelection(string text)
    {
        if (Window == IntPtr.Zero || Capture() != this) return EditResult.Rejected;
        return ReplaceInEdit(Focus, ProcessId, text);
    }

    internal static EditResult ReplaceInEdit(IntPtr field, uint expectedProcess, string text)
    {
        if (field == IntPtr.Zero || GetWindowThreadProcessId(field, out uint pid) == 0 || pid != expectedProcess) return EditResult.Rejected;
        string type = ClassName(field);
        if (!type.Equals("Edit", StringComparison.OrdinalIgnoreCase) &&
            !type.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase) &&
            !type.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase)) return EditResult.Unsupported;
        int style = GetWindowLong(field, -16);
        if ((style & 0x800) != 0 || ((style & 4) == 0 && text.IndexOfAny(['\n', '\r']) >= 0)) return EditResult.Rejected;
        const uint EM_GETSEL = 0xB0, EM_REPLACESEL = 0xC2;
        // Compare only the selection offsets. Do not read the user's text or retry a timed-out insert.
        if (SendMessageTimeout(field, EM_GETSEL, 0, null, 2, 180, out var before) == IntPtr.Zero ||
            SendMessageTimeout(field, EM_REPLACESEL, 1, text, 2, 400, out _) == IntPtr.Zero ||
            SendMessageTimeout(field, EM_GETSEL, 0, null, 2, 180, out var after) == IntPtr.Zero)
            return EditResult.Rejected;
        return before == after && (uint)before != uint.MaxValue ? EditResult.Rejected : EditResult.Done;
    }

    internal enum InputResult { Sent, FocusChanged, ClipboardChanged, Blocked, Partial }

    // Send one batch of literal UTF-16 key pairs. No physical Enter, Tab or
    // modifier keys, no second attempt if the destination accepted a prefix.
    internal InputResult TypeLine(string text)
    {
        if (!Insertion.CanType(text)) throw new ArgumentException("Expected a short plain line.", nameof(text));
        var keys = new Input[text.Length * 2];
        for (int i = 0; i < text.Length; ++i)
        {
            keys[i * 2] = Unicode(text[i], false);
            keys[i * 2 + 1] = Unicode(text[i], true);
        }
        return Send(keys);
    }

    internal InputResult TypeSecret(ReadOnlySpan<byte> plain)
    {
        var text = MemoryMarshal.Cast<byte, char>(plain);
        if (!VaultStore.SafeLine(text)) return InputResult.Blocked;
        var keys = GC.AllocateArray<Input>(text.Length * 2, pinned: true);
        try
        {
            for (int i = 0; i < text.Length; ++i)
            {
                keys[2 * i] = Unicode(text[i], false);
                keys[2 * i + 1] = Unicode(text[i], true);
            }
            return Send(keys);
        }
        finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(keys.AsSpan())); }
    }

    internal InputResult Paste(WindowsClipboard.Stamp stamp)
    {
        Input[] keys = [Key(0x11), Key(0x56), Key(0x56, true), Key(0x11, true)];
        return Send(keys, stamp);
    }

    private static bool Owned(IntPtr window) => GetWindowThreadProcessId(window, out uint process) != 0 && process == Environment.ProcessId;

    private InputResult Send(Input[] keys, WindowsClipboard.Stamp? stamp = null, bool control = false)
    {
        if (Window == IntPtr.Zero || Focus == IntPtr.Zero || KeysHeld(control) || Capture() != this)
            return InputResult.FocusChanged;
        if (stamp.HasValue && !stamp.Value.IsCurrent) return InputResult.ClipboardChanged;
        uint count = SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>());
        return count == keys.Length ? InputResult.Sent : count == 0 ? InputResult.Blocked : InputResult.Partial;
    }

    private static bool KeysHeld(bool control) => Down(0x10) || (!control && Down(0x11)) || Down(0x12) || Down(0x5B) || Down(0x5C)
        || Down(0x0D) || Down(0x56) || Down(1);
    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    private static Input Unicode(char code, bool up) => new()
    {
        Type = 1, KeyData = new KeyboardInput { Scan = code, Flags = up ? 0x0006u : 0x0004u }
    };
    private static Input Key(ushort code, bool up = false) => new()
    {
        Type = 1, KeyData = new KeyboardInput { VirtualKey = code, Flags = up ? 2u : 0u }
    };

    // The INPUT union must have room for MOUSEINPUT, even for keyboard events.
    [StructLayout(LayoutKind.Sequential)] private struct Input
    {
        public uint Type;
        public KeyboardInput KeyData;
        public long Padding;
    }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput
    {
        public ushort VirtualKey, Scan;
        public uint Flags, Time;
        public nuint ExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ThreadInfo
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr field, uint message, nuint wparam, string? value, uint flags, uint timeout, out nuint result);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref ThreadInfo info);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
