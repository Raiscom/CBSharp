using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CBSharp;

internal static class Activation
{
    // Reading the selection takes a moment. If the user releases the shortcut meanwhile, that input
    // goes to the other program and Windows refuses to activate our window. An empty mouse event
    // makes this process the source of the last input again. It moves and clicks nothing.
    internal static bool Take(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return false;
        if (GetForegroundWindow() == handle || (window.Activate() && GetForegroundWindow() == handle)) return true;
        Input[] nothing = [new Input()];
        SendInput(1, nothing, Marshal.SizeOf<Input>());
        SetForegroundWindow(handle);
        return GetForegroundWindow() == handle;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Input
    {
        public uint Type; // 0 is a mouse event.
        public MouseInput Mouse;
    }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nuint ExtraInfo;
    }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
}

// Deactivated never comes for a popup that did not become active. While the popup is open,
// check the mouse buttons and Esc directly, so that it can always be closed.
internal sealed class OutsideWatch
{
    internal readonly record struct State(bool Button, bool Inside, bool Escape);
    private readonly DispatcherTimer timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly Window window;
    private bool held;
    internal Func<State> Read { get; set; }

    internal OutsideWatch(Window window, Action dismiss)
    {
        this.window = window;
        Read = ReadInput;
        timer.Tick += (_, _) =>
        {
            var now = Read();
            bool pressed = now.Button && !held;
            held = now.Button;
            // Esc has its own meaning in an active popup, such as clearing the search.
            if ((pressed && !now.Inside && window.IsVisible) || (now.Escape && !window.IsActive && window.IsVisible)) dismiss();
        };
        window.IsVisibleChanged += (_, _) =>
        {
            if (!window.IsVisible) { timer.Stop(); return; }
            _ = ReadInput(); // Forget presses made before the popup was opened.
            held = Read().Button;
            timer.Start();
        };
    }

    private State ReadInput()
    {
        // The low bit reports a click that began and ended between two checks.
        static bool Down(int key) => (GetAsyncKeyState(key) & 0x8001) != 0;
        bool button = Down(1) | Down(2) | Down(4), escape = Down(0x1B);
        bool inside = Mouse.Captured != null;
        if (button && !inside && GetCursorPos(out var point))
        {
            // Transparent corners belong to the window below. Our own tooltips count as inside.
            GetWindowThreadProcessId(WindowFromPoint(point), out uint process);
            inside = process == Environment.ProcessId;
        }
        return new(button, inside, escape);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Position { public int X, Y; }
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Position point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Position point);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
