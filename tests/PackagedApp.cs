using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Input;

namespace CBSharp.Tests;

// Smoke-test only a fresh copy. The process is started on a new non-interactive
// desktop. Messages are sent solely to a verified window of that child process.
internal static class PackagedApp
{
    internal static int Run(string package)
    {
        string id = "CBSharpPackage" + Guid.NewGuid().ToString("N");
        string dir = Path.Combine(AppContext.BaseDirectory, id);
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "CBSharp.exe");
        File.Copy(package, file);
        var store = new LibraryStore(Path.Combine(dir, "Data"));
        var testKey = new Shortcut(ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt, Key.F9);
        store.Save(store.Load(out _) with { Shortcut = testKey });
        var desktop = CreateDesktop(id, null, IntPtr.Zero, 0, 0x02000000, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            using var app = Start(id, file, dir, Autostart.Argument);
            try
            {
                IntPtr panel = IntPtr.Zero;
                WaitFor(() =>
                {
                    if (app.HasExited) throw new InvalidOperationException("Early exit: " + app.ExitCode);
                    EnumDesktopWindows(desktop, (hwnd, _) =>
                    {
                        GetWindowThreadProcessId(hwnd, out int pid);
                        if (pid != app.Id) return true;
                        var name = new StringBuilder(160);
                        GetWindowText(hwnd, name, 160);
                        if (!name.ToString().Contains("Быстрый буфер")) return true;
                        panel = hwnd;
                        return false;
                    }, 0);
                    return panel != IntPtr.Zero;
                }, "Standalone EXE creates the hotkey window", 20000);

                var library = LibraryStore.Read(Path.Combine(dir, "Data", "library.json"));
                Check(library.Items.Count == 9 && library.Shortcut == testKey, "Portable library retained beside executable");
                Check(!IsWindowVisible(panel), "No targetless wheel on startup");
                Thread.Sleep(400);
                Send(app, panel, 0x0312, 0x412);
                WaitFor(() => IsWindowVisible(panel), "First hotkey opens wheel");
                Send(app, panel, 0x0010); // WM_CLOSE
                WaitFor(() => !IsWindowVisible(panel) && !app.HasExited, "Closing leaves app in tray");
                Send(app, panel, 0x0312, 0x412); // WM_HOTKEY
                WaitFor(() => IsWindowVisible(panel), "Packaged hotkey handler reopens panel");
                Send(app, panel, 0x0010);
                WaitFor(() => !IsWindowVisible(panel), "Hidden again");
                bool EditorVisible()
                {
                    bool visible = false;
                    EnumDesktopWindows(desktop, (hwnd, _) =>
                    {
                        GetWindowThreadProcessId(hwnd, out int pid);
                        if (pid != app.Id || !IsWindowVisible(hwnd)) return true;
                        var title = new StringBuilder(160);
                        GetWindowText(hwnd, title, 160);
                        visible = title.ToString().Contains("Записи");
                        return !visible;
                    }, 0);
                    return visible;
                }
                using (var startup = Start(id, file, dir, Autostart.Argument))
                {
                    try
                    {
                        Check(startup.WaitForExit(8000) && startup.ExitCode == 0, "Startup with Windows exits if CB# is already running");
                        Thread.Sleep(600);
                        Check(!EditorVisible(), "Startup with Windows does not open the editor");
                    }
                    finally { StopTestChild(startup); }
                }
                using var second = Start(id, file, dir);
                try
                {
                    Check(second.WaitForExit(8000) && second.ExitCode == 0, "Second copy exits normally");
                    WaitFor(() => EditorVisible() && !IsWindowVisible(panel), "Second launch opens the editor, not a wheel without a destination");
                }
                finally { StopTestChild(second); }
                Send(app, panel, 0x0012); // WM_QUIT for this test process only
                app.WaitForExit(2500);
            }
            finally { StopTestChild(app); }
            CheckFirstStart(id, file, desktop);
        }
        finally
        {
            CloseDesktop(desktop);
            File.Delete(file); // Only the test copy in the newly created GUID directory.
        }
        return 0;
    }

    // A new user gets the welcome page, an existing one gets the list of changes once after an update.
    private static void CheckFirstStart(string id, string source, IntPtr desktop)
    {
        string dir = Path.Combine(Path.GetDirectoryName(source)!, "first"), file = Path.Combine(dir, "CBSharp.exe"), data = Path.Combine(dir, "Data", "library.json");
        Directory.CreateDirectory(dir);
        File.Copy(source, file);
        bool Guide(Process app, out IntPtr wheel)
        {
            bool guide = false;
            IntPtr found = IntPtr.Zero;
            EnumDesktopWindows(desktop, (hwnd, _) =>
            {
                GetWindowThreadProcessId(hwnd, out int pid);
                if (pid != app.Id) return true;
                var title = new StringBuilder(160);
                GetWindowText(hwnd, title, 160);
                if (title.ToString().Contains("Быстрый буфер")) found = hwnd;
                if (title.ToString().Contains("Как пользоваться") && IsWindowVisible(hwnd)) guide = true;
                return true;
            }, 0);
            wheel = found;
            return guide;
        }
        void Launch(bool expected, string message, string? argument)
        {
            using var app = Start(id, file, dir, argument);
            try
            {
                IntPtr wheel = IntPtr.Zero;
                if (expected) WaitFor(() => Guide(app, out wheel), message, 20000);
                else
                {
                    var timer = Stopwatch.StartNew();
                    while (wheel == IntPtr.Zero && timer.ElapsedMilliseconds < 20000) { Guide(app, out wheel); Thread.Sleep(100); }
                    Thread.Sleep(1200);
                    Check(wheel != IntPtr.Zero && !Guide(app, out _), message);
                }
                Send(app, wheel, 0x0012);
                app.WaitForExit(4000);
            }
            finally { StopTestChild(app); }
        }
        try
        {
            Launch(true, "The first start opens the welcome page", "--default-ru");
            string version = Updater.Current.ToString();
            Check(LibraryStore.Read(data).SeenVersion == version, "The welcome page is remembered");
            Launch(false, "The next start is quiet", "--default-ru");
            var store = new LibraryStore(Path.Combine(dir, "Data"));
            store.Save(store.Load(out _) with { SeenVersion = "0.9.0" });
            Launch(false, "Nothing opens while signing in to Windows", Autostart.Argument);
            Launch(true, "The first start after an update shows what is new", "--default-ru");
            Launch(false, "It is shown once", "--default-ru");
        }
        finally { File.Delete(file); }
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
        Console.WriteLine("PASS  " + message);
    }

    private static void WaitFor(Func<bool> condition, string message, int timeout = 4000)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < timeout)
        {
            if (condition()) { Check(true, message); return; }
            Thread.Sleep(100);
        }
        throw new TimeoutException(message);
    }

    private static Process Start(string desktop, string file, string dir, string? argument = null)
    {
        var info = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = desktop };
        // CreateProcess may write to this buffer, so it cannot be a string.
        var command = argument == null ? null : $"\"{file}\" {argument}\0".ToCharArray();
        if (!CreateProcess(file, command, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, dir, ref info, out var process))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var child = Process.GetProcessById(process.Pid);
            _ = child.SafeHandle;
            return child;
        }
        finally { CloseHandle(process.Process); CloseHandle(process.Thread); }
    }

    private static void Send(Process child, IntPtr panel, uint message, nint id = 0)
    {
        GetWindowThreadProcessId(panel, out int pid);
        if (child.HasExited || pid != child.Id || !PostMessage(panel, message, id, IntPtr.Zero))
            throw new InvalidOperationException("Test window no longer available");
    }

    private static void StopTestChild(Process child)
    {
        if (!child.HasExited)
        {
            child.Kill();
            child.WaitForExit(2500);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Startup
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, Width, Height, XChars, YChars, Fill, Flags;
        public short Show, ReservedSize;
        public IntPtr Reserved2, In, Out, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Child { public IntPtr Process, Thread; public int Pid, Tid; }
    private delegate bool EnumCallback(IntPtr hwnd, nint extra);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string file, char[]? commandLine, IntPtr security, IntPtr threadSecurity, bool inherit,
        uint flags, IntPtr env, string dir, ref Startup startup, out Child child);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, string? device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern bool EnumDesktopWindows(IntPtr desktop, EnumCallback handler, nint extra);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, nint id, IntPtr param);
}
