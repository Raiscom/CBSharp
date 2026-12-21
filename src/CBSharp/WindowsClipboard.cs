using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace CBSharp;

internal static class WindowsClipboard
{
    private const uint UnicodeText = 13;
    private static readonly uint Exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");

    // CloseClipboard can publish synthesized formats. Only a stamp taken after
    // closing, while the wheel still owns the data, describes this paste.
    internal readonly record struct Stamp(IntPtr Owner, uint Sequence)
    {
        internal bool Matches(IntPtr owner, uint sequence) =>
            Owner != IntPtr.Zero && owner == Owner && Sequence != 0 && sequence == Sequence;
        internal bool IsCurrent => Matches(GetClipboardOwner(), GetClipboardSequenceNumber());
    }

    internal static async Task<Stamp?> CopyAsync(IntPtr owner, string body, bool exclude)
    {
        if (owner == IntPtr.Zero || (exclude && Exclude == 0)) return null;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (OpenClipboard(owner))
            {
                bool closed;
                try
                {
                    if (!EmptyClipboard() || (exclude && !Put(Exclude, [1, 0, 0, 0]))
                        || !Put(UnicodeText, System.Text.Encoding.Unicode.GetBytes(body + '\0'))) return null;
                }
                finally { closed = CloseClipboard(); }
                if (!closed) return null;
                var stamp = new Stamp(owner, GetClipboardSequenceNumber());
                return stamp;
            }
            await Task.Delay(25);
        }
        return null;
    }

    private static bool Put(uint format, byte[] bytes)
    {
        IntPtr memory = GlobalAlloc(0x0002, (nuint)bytes.Length);
        if (memory == IntPtr.Zero) return false;
        try
        {
            var data = GlobalLock(memory);
            if (data == IntPtr.Zero) return false;
            try { Marshal.Copy(bytes, 0, data, bytes.Length); }
            finally { GlobalUnlock(memory); }
            if (SetClipboardData(format, memory) == IntPtr.Zero) return false;
            memory = IntPtr.Zero; // The system owns the handle now.
            return true;
        }
        finally
        {
            if (memory != IntPtr.Zero) GlobalFree(memory);
        }
    }

    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] internal static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
}
