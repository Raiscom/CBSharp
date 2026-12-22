using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace CBSharp;

internal static class WindowsClipboard
{
    private const uint UnicodeText = 13;
    private static readonly uint SecretMark = RegisterClipboardFormat("CBSharp.Secret");
    private static readonly uint Exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");

    // CloseClipboard can publish synthesized formats. Only a stamp taken after
    // closing, while the wheel still owns the data, describes this paste.
    internal readonly record struct Stamp(IntPtr Owner, uint Sequence)
    {
        internal bool Matches(IntPtr owner, uint sequence) =>
            Owner != IntPtr.Zero && owner == Owner && Sequence != 0 && sequence == Sequence;
        internal bool IsCurrent => Matches(GetClipboardOwner(), GetClipboardSequenceNumber());
    }

    internal static Task<Stamp?> CopyAsync(IntPtr owner, string body, bool exclude) =>
        CopyAsync(owner, System.Text.Encoding.Unicode.GetBytes(body + '\0'), exclude, false);

    // The marker shows that the clipboard still holds a password copied by CB#.
    internal static async Task<Stamp?> CopyAsync(IntPtr owner, byte[] text, bool exclude, bool secret)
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
                        || (secret && !Put(SecretMark, [1, 0, 0, 0])) || !Put(UnicodeText, text)) return null;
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

    // False means that the clipboard is busy and the password may still be there.
    internal static bool ClearSecret()
    {
        if (!IsClipboardFormatAvailable(SecretMark)) return true;
        for (int attempt = 0; !OpenClipboard(IntPtr.Zero); attempt++)
        {
            if (attempt == 4) return false;
            System.Threading.Thread.Sleep(20);
        }
        try { return !IsClipboardFormatAvailable(SecretMark) || EmptyClipboard(); }
        finally { CloseClipboard(); }
    }

    private static readonly uint[] LineMarks =
        [RegisterClipboardFormat("MSDEVLineSelect"), RegisterClipboardFormat("VisualStudioEditorOperationsLineCutCopyClipboardTag")];
    private static readonly uint WebData = RegisterClipboardFormat("Chromium Web Custom MIME Data Format");
    private static readonly byte[] WebLineMark = System.Text.Encoding.Unicode.GetBytes("\"isFromEmptySelection\":true");

    // Code editors copy the current line when nothing is selected and mark such a copy.
    internal static async Task<bool> IsLineCopy(IntPtr owner)
    {
        if (Array.Exists(LineMarks, IsClipboardFormatAvailable)) return true;
        if (!IsClipboardFormatAvailable(WebData) || !await OpenAsync(owner)) return false;
        try { return Read(WebData) is { } data && data.AsSpan().IndexOf(WebLineMark) >= 0; }
        finally { CloseClipboard(); }
    }

    // The clipboard must be open.
    private static byte[]? Read(uint format, long limit = SavedLimit)
    {
        var memory = GetClipboardData(format);
        long size = memory == IntPtr.Zero ? 0 : (long)GlobalSize(memory);
        if (size == 0 || size > limit) return null;
        var source = GlobalLock(memory);
        if (source == IntPtr.Zero) return null;
        var data = new byte[size];
        try { Marshal.Copy(source, data, 0, data.Length); }
        finally { GlobalUnlock(memory); }
        return data;
    }

    // Formats that are plain memory blocks and enough to bring back text, pictures and files.
    private const long SavedLimit = 160L << 20;
    private static readonly HashSet<uint> Kept =
    [
        UnicodeText, 8, 17, 15, SecretMark, Exclude, // 8 and 17 are bitmaps, 15 is a file list.
        RegisterClipboardFormat("HTML Format"), RegisterClipboardFormat("Rich Text Format"), RegisterClipboardFormat("PNG"),
        RegisterClipboardFormat("Preferred DropEffect"), RegisterClipboardFormat("CanIncludeInClipboardHistory"),
        RegisterClipboardFormat("CanUploadToCloudClipboard")
    ];

    // Restorable is false if the clipboard has data, but none of it can be kept.
    internal sealed record Saved(List<(uint Format, byte[] Data)> Parts, bool Restorable);

    // Null means that another program holds the clipboard.
    internal static async Task<Saved?> SaveAsync(IntPtr owner)
    {
        if (!await OpenAsync(owner)) return null;
        try
        {
            var parts = new List<(uint, byte[])>();
            bool any = false, picture = false;
            long total = 0;
            for (uint format = 0; (format = EnumClipboardFormats(format)) != 0;)
            {
                any = true;
                // Windows converts one bitmap format into the other.
                if (!Kept.Contains(format) || (format is 8 or 17 && picture)) continue;
                if (Read(format, SavedLimit - total) is not { } data) continue;
                parts.Add((format, data));
                picture |= format is 8 or 17;
                total += data.Length;
            }
            return new Saved(parts, !any || parts.Count > 0);
        }
        finally { CloseClipboard(); }
    }

    // Puts the previous content back unless something else was copied since.
    internal static async Task<bool> RestoreAsync(IntPtr owner, Saved saved, uint sequence)
    {
        try
        {
            if (!saved.Restorable || !await OpenAsync(owner)) return false;
            try
            {
                if (GetClipboardSequenceNumber() != sequence || !EmptyClipboard()) return false;
                // It is already in the Win+V history.
                if (saved.Parts.Count > 0 && saved.Parts.TrueForAll(x => x.Format != Exclude)) Put(Exclude, [1, 0, 0, 0]);
                bool complete = true;
                foreach (var (format, data) in saved.Parts) complete &= Put(format, data);
                return complete;
            }
            finally { CloseClipboard(); }
        }
        finally
        {
            foreach (var (_, data) in saved.Parts) System.Security.Cryptography.CryptographicOperations.ZeroMemory(data);
        }
    }

    private static async Task<bool> OpenAsync(IntPtr owner)
    {
        if (owner == IntPtr.Zero) return false;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (OpenClipboard(owner)) return true;
            await Task.Delay(25);
        }
        return false;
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
    [DllImport("user32.dll")] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr memory);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
}
