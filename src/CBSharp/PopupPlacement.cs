using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace CBSharp;

internal static class PopupPlacement
{
    internal static void NearPointer(Window window)
    {
        var anchor = Forms.Cursor.Position;
        var area = Forms.Screen.FromPoint(anchor).WorkingArea;
        var handle = new WindowInteropHelper(window).Handle;
        double scale = GetDpiForMonitor(MonitorFromPoint(anchor, 2), 0, out uint raw, out _) == 0 ? raw / 96d : 1;
        window.MaxHeight = area.Height / scale;
        window.SizeChanged += (_, _) =>
        {
            int w = (int)Math.Ceiling(window.ActualWidth * scale);
            int h = (int)Math.Ceiling(window.ActualHeight * scale);
            int x = Math.Clamp(anchor.X - w / 2, area.Left, Math.Max(area.Left, area.Right - w));
            int y = Math.Clamp(anchor.Y - (int)(95 * scale), area.Top, Math.Max(area.Top, area.Bottom - h));
            SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
        };
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
