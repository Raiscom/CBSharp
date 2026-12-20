using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CBSharp.Tests;

// Explicit opt-in integration test. The only possible target is this test's
// own child window. No file, clipboard content, terminal or user app is used.
internal static class DirectInputChecks
{
    private static Clip Greeting => Library.Starter().Items[1];

    internal static int Pad()
    {
        var field = new TextBox { Text = "[заменить]", Padding = new Thickness(10), FontSize = 17 };
        var window = new Window
        {
            Title = "CB# · Проверка вставки", Content = field, Width = 480, Height = 145,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(55) };
        timeout.Tick += (_, _) => { timeout.Stop(); window.Close(); };
        window.ContentRendered += (_, _) =>
        {
            window.Activate();
            field.Focus();
            field.Select(1, 8);
            Console.WriteLine(new WindowInteropHelper(window).Handle.ToInt64());
            Console.Out.Flush();
        };
        field.TextChanged += (_, _) =>
        {
            timeout.Stop();
            timeout.Interval = TimeSpan.FromMilliseconds(450);
            timeout.Start();
        };
        timeout.Start();
        window.ShowDialog();
        return field.Text == "[" + Greeting.Body + "]" ? 0 : 1;
    }

    internal static int Run(bool altS = false)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int result = 1;
        app.Startup += async (_, _) =>
        {
            try { await CheckSelection(altS); result = 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(); }
        };
        app.Run();
        return result;
    }

    private static void CheckEdges(WheelWindow wheel)
    {
        // Render only the test popup, including its adorner layer, never the desktop.
        int w = (int)wheel.ActualWidth, h = (int)wheel.ActualHeight;
        var image = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        image.Render(wheel);
        var pixels = new byte[w * h * 4];
        image.CopyPixels(pixels, w * 4, 0);
        if (pixels[4 * (w * (h / 2) + w / 2) + 3] == 0) throw new InvalidOperationException("Wheel not rendered");
        for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
                if ((x < 5 || x >= w - 5 || y < 5 || y >= h - 5) && pixels[4 * (y * w + x) + 3] != 0)
                    throw new InvalidOperationException($"Unexpected border at ({x},{y})");
        Console.WriteLine($"PASS  Popup {w}x{h} has a transparent five-pixel border on every side");
    }

    private static async Task CheckSelection(bool altS)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(DirectInputChecks).Assembly.Location);
        start.ArgumentList.Add("--paste-pad");
        using var pad = Process.Start(start) ?? throw new InvalidOperationException("No child process");
        string? value = await pad.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(6));
        if (!long.TryParse(value, out var hwnd) || hwnd == 0) throw new InvalidOperationException("Missing test HWND");
        var expected = new PasteTarget((nint)hwnd, (nint)hwnd, (uint)pad.Id);
        Console.WriteLine("Waiting for the separate CB# test field");
        for (int i = 0; i < 1500 && !pad.HasExited && PasteTarget.Capture() != expected; i++) await Task.Delay(25);
        if (pad.HasExited || PasteTarget.Capture() != expected)
            throw new InvalidOperationException("Test field is not foreground. Stopped without typing.");
        var library = Library.Starter() with { Layout = altS ? MenuLayout.Direct : MenuLayout.Folders };
        int calls = 0;
        string? warning = null;
        var wheel = new WheelWindow(() => library)
        {
            Notify = message => warning = message,
            Insert = (target, owner, entry, copy, settings) =>
            {
                if (target != expected || pad.HasExited || copy || !settings.DirectInput ||
                    !Insertion.CanType(entry.Body) || entry.Body != Greeting.Body || ++calls != 1)
                    throw new InvalidOperationException("Unexpected selection, focus or paste mode. Stopped without typing.");
                return Insertion.Run(target, owner, entry, copy, settings);
            }
        };
        _ = new WindowInteropHelper(wheel).EnsureHandle();
        wheel.Prepare();
        uint sequence = WindowsClipboard.GetClipboardSequenceNumber();
        if (altS)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var key = new Hotkey(new WindowInteropHelper(wheel).Handle, () =>
            {
                if (pad.HasExited || PasteTarget.Capture() != expected) return;
                wheel.Toggle();
                ready.TrySetResult();
            });
            if (!key.TryChange(new Shortcut(ModifierKeys.Alt, Key.S), () => true))
                throw new InvalidOperationException("Alt+S is already in use");
            Console.WriteLine("Press Alt+S in the focused CB# test field");
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(32));
            Console.WriteLine("PASS  Alt+S invoked the live wheel");
        }
        else wheel.Toggle();
        await Task.Delay(180);
        if (!wheel.IsActive || !wheel.Dial.IsKeyboardFocused) throw new InvalidOperationException("Wheel did not receive focus");
        CheckEdges(wheel);
        // The isolated suite checks the hover timer. Don't depend on mouse moves
        // from the interactive desktop while testing the final click.
        if (!altS) wheel.Dial.Expand(1);
        int slot = wheel.Dial.Hit(altS ? Wheel.Polar(60, 110) : Wheel.Polar(wheel.Dial.ChildAngle(0), 217));
        wheel.BeginPress(slot, MouseButton.Left);
        await wheel.EndPress(slot, MouseButton.Left);
        if (calls != 1 || wheel.IsVisible || warning != null)
            throw new InvalidOperationException(warning ?? "Click did not trigger a single insertion");
        await pad.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        if (pad.ExitCode != 0) throw new InvalidOperationException("Selected text was not replaced exactly once");
        Console.WriteLine("PASS  Single selection, real Unicode input in a second WPF process, exact Russian greeting");
        if (sequence == 0 || sequence != WindowsClipboard.GetClipboardSequenceNumber())
            throw new InvalidOperationException("Clipboard sequence changed during the test");
        Console.WriteLine("PASS  Windows clipboard sequence unchanged");
    }
}
