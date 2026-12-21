using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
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
// own child window. No user files, clipboard content, terminal or user app is used.
internal static class DirectInputChecks
{
    private static Clip Greeting => Library.Starter().Items[1];

    private const string Example = "CB-demo-42";

    internal static int Pad(bool protectedField = false)
    {
        var field = new TextBox { Text = "[заменить]", Padding = new Thickness(10), FontSize = 17 };
        var masked = new PasswordBox { Padding = new Thickness(10), FontSize = 17 };
        var window = new Window
        {
            Title = "CB# · Проверка вставки", Content = protectedField ? masked : field, Width = 480, Height = 145,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(40) };
        timeout.Tick += (_, _) => { timeout.Stop(); window.Close(); };
        window.ContentRendered += (_, _) =>
        {
            window.Activate();
            if (protectedField) masked.Focus();
            else { field.Focus(); field.Select(1, 8); }
            Console.WriteLine(new WindowInteropHelper(window).Handle.ToInt64());
            Console.Out.Flush();
        };
        void Complete(object sender, RoutedEventArgs args)
        {
            timeout.Stop();
            timeout.Interval = TimeSpan.FromMilliseconds(450);
            timeout.Start();
        }
        field.TextChanged += Complete;
        masked.PasswordChanged += Complete;
        timeout.Start();
        window.ShowDialog();
        return (protectedField ? masked.Password == Example : field.Text == "[" + Greeting.Body + "]") ? 0 : 1;
    }

    internal static int Run(bool altS = false, bool protectedField = false, bool simulate = false)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                app.Resources = new ResourceDictionary { Source = new Uri("/CBSharp;component/Theme.xaml", UriKind.Relative) };
                Ui.Apply(UiLanguage.Russian);
                await CheckSelection(altS, protectedField, simulate);
                result = 0;
            }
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
        var center = wheel.Dial.TranslatePoint(new Point(Wheel.Center, Wheel.Center), wheel);
        if (pixels[4 * (w * (int)center.Y + (int)center.X) + 3] == 0) throw new InvalidOperationException("Wheel not rendered");
        for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
                if ((x < 5 || x >= w - 5 || y < 5 || y >= h - 5) && pixels[4 * (y * w + x) + 3] != 0)
                    throw new InvalidOperationException($"Unexpected border at ({x},{y})");
        Console.WriteLine($"PASS  Popup {w}x{h} has a transparent five-pixel border on every side");
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, uint message, nint id, nint value);

    private static async Task CheckSelection(bool altS, bool protectedField, bool simulate)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(DirectInputChecks).Assembly.Location);
        start.ArgumentList.Add(protectedField ? "--protected-pad" : "--paste-pad");
        using var pad = Process.Start(start) ?? throw new InvalidOperationException("No child process");
        string? value = await pad.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(6));
        if (!long.TryParse(value, out var hwnd) || hwnd == 0) throw new InvalidOperationException("Missing test HWND");
        var expected = new PasteTarget((nint)hwnd, (nint)hwnd, (uint)pad.Id);
        Console.WriteLine("Waiting for the separate CB# test field");
        if (PasteTarget.Capture() != expected) expected.Restore();
        for (int i = 0; i < 240 && !pad.HasExited && PasteTarget.Capture() != expected; i++) await Task.Delay(25);
        if (pad.HasExited || PasteTarget.Capture() != expected)
            throw new InvalidOperationException("Test field is not foreground. Stopped without typing.");
        var library = Library.Starter() with { Layout = altS ? MenuLayout.Direct : MenuLayout.Folders };
        int calls = 0;
        string? warning = null;
        PasswordTarget? field = null;
        var wheel = new WheelWindow(() => library)
        {
            Notify = message => warning = message,
            SaveSelection = _ => throw new InvalidOperationException("Unexpected save"),
            SafeRequested = (target, _, _) => field = target,
            Insert = (target, owner, entry, copy, settings) =>
            {
                if (target != expected || pad.HasExited || copy || !settings.DirectInput ||
                    !Insertion.CanType(entry.Body) || entry.Body != Greeting.Body || ++calls != 1)
                    throw new InvalidOperationException("Unexpected selection, focus or paste mode. Stopped without typing.");
                return Insertion.Run(target, owner, entry, copy, settings);
            }
        };
        wheel.Dial.ToolsEnabled = true;
        _ = new WindowInteropHelper(wheel).EnsureHandle();
        wheel.Prepare();
        uint sequence = WindowsClipboard.GetClipboardSequenceNumber();
        if (altS)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var key = new Hotkey(new WindowInteropHelper(wheel).Handle, async () =>
            {
                if (pad.HasExited || PasteTarget.Capture() != expected) return;
                await wheel.InvokeAsync(Shortcut.Default);
                ready.TrySetResult();
            });
            if (!key.TryChange(new Shortcut(ModifierKeys.Alt, Key.S), () => true))
                throw new InvalidOperationException("Alt+S is already in use");
            if (simulate)
            {
                // Post WM_HOTKEY to our own test picker. No system keystroke.
                if (!PostMessage(new WindowInteropHelper(wheel).Handle, 0x0312, 0x412, 0x00530001))
                    throw new InvalidOperationException("Failed to post test message");
            }
            else Console.WriteLine("Press Alt+S in the focused CB# test field");
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(simulate ? 3 : 32));
            Console.WriteLine(simulate ? "PASS  Registered Alt+S and handled simulated WM_HOTKEY" : "PASS  Alt+S invoked the live wheel");
        }
        else await wheel.InvokeAsync(Shortcut.Default);
        await Task.Delay(180);
        if (!wheel.IsActive || !wheel.IsKeyboardFocusWithin) throw new InvalidOperationException("Wheel did not receive focus");
        CheckEdges(wheel);
        if (protectedField)
        {
            if (wheel.Quick != null) throw new InvalidOperationException("Password field treated as plain text");
            await wheel.Choose(MenuModel.Safe);
            if (field == null || field.Target != expected || pad.HasExited) throw new InvalidOperationException("Password target was not recognized");
            using var safe = new VaultStore(Path.GetFullPath(Path.Combine("artifacts", "runs", Guid.NewGuid().ToString("N"))));
            using var master = new SecureString();
            foreach (char c in "temporary demo credential") master.AppendChar(c);
            if (!await safe.UnlockAsync(master)) throw new InvalidOperationException("Cannot initialize disposable vault");
            var id = safe.Save("Example", Encoding.Unicode.GetBytes(Example), 60);
            if (pad.HasExited || PasteTarget.Capture() != expected) throw new InvalidOperationException("Child lost focus");
            var popup = new VaultWindow(safe, 60, true);
            popup.ContentRendered += (_, _) =>
            {
                var row = (DockPanel)popup.Entries.Children[0];
                var choose = (Button)row.Children[1];
                choose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (popup.IsVisible) popup.Close();
            };
            popup.ShowDialog();
            if (pad.HasExited || popup.Selected != id || !await field.InsertAsync(safe, id))
                throw new InvalidOperationException("Test password field did not receive input");
            await pad.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            if (pad.ExitCode != 0 || sequence == 0 || sequence != WindowsClipboard.GetClipboardSequenceNumber())
                throw new InvalidOperationException("Wrong protected field result or clipboard changed");
            Console.WriteLine("PASS  Synthetic secret reached the protected child field. Clipboard unchanged.");
            return;
        }
        if (wheel.Quick?.Filter.IsKeyboardFocused != true) throw new InvalidOperationException("Selected text did not open the save panel");
        Console.WriteLine("PASS  Captured child selection, opened panel and wheel together");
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
