using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

    internal static int Run(bool altS = false, bool protectedField = false, bool simulate = false, bool copying = false, bool browser = false, bool frames = false, bool heavy = false, bool hint = false)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                app.Resources = new ResourceDictionary { Source = new Uri("/CBSharp;component/Theme.xaml", UriKind.Relative) };
                Ui.Apply(UiLanguage.Russian);
                await (frames ? CheckFrames() : browser ? CheckBrowser(heavy, hint) : copying ? CheckCopy() : CheckSelection(altS, protectedField, simulate));
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(); }
        };
        app.Run();
        return result;
    }

    private const string Sample = "Новый текст\r\nвторая строка";

    // Like many programs, it copies on Ctrl+C but does not expose the selection to Windows.
    internal static int CopyPad(bool backdrop = false)
    {
        var surface = new Border { Focusable = true, Background = backdrop ? Brushes.Magenta : Brushes.White };
        var window = new Window
        {
            Title = "CB# · Проверка копирования", Content = surface, Width = 480, Height = 145,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, WindowState = backdrop ? WindowState.Maximized : WindowState.Normal
        };
        surface.KeyDown += (_, e) =>
        {
            if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) Clipboard.SetText(Sample);
        };
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timeout.Tick += (_, _) => window.Close();
        window.ContentRendered += (_, _) =>
        {
            window.Activate();
            surface.Focus();
            Console.WriteLine(new WindowInteropHelper(window).Handle.ToInt64());
            Console.Out.Flush();
        };
        timeout.Start();
        window.ShowDialog();
        return 0;
    }

    // Records the area of the wheel over a plain window and looks for frames where it disappears,
    // moves or shows its previous state. Nothing outside that window is captured.
    private sealed class Recorder(System.Drawing.Rectangle area)
    {
        private readonly System.Collections.Generic.List<(double Time, byte[] Pixels)> frames = [];
        private volatile bool stop;
        private System.Threading.Thread? thread;
        private readonly Stopwatch clock = Stopwatch.StartNew();

        internal void Start()
        {
            thread = new System.Threading.Thread(() =>
            {
                using var image = new System.Drawing.Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                using var g = System.Drawing.Graphics.FromImage(image);
                while (!stop && frames.Count < 120)
                {
                    g.CopyFromScreen(area.Location, System.Drawing.Point.Empty, area.Size);
                    var data = image.LockBits(new(0, 0, area.Width, area.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, image.PixelFormat);
                    var pixels = new byte[data.Stride * area.Height];
                    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                    image.UnlockBits(data);
                    if (frames.Count == 0 || !pixels.AsSpan().SequenceEqual(frames[^1].Pixels)) frames.Add((clock.Elapsed.TotalMilliseconds, pixels));
                    System.Threading.Thread.Sleep(1);
                }
            });
            thread.Start();
        }

        // Shares of the given points that are covered by the wheel, for every distinct frame.
        internal (double Time, double Share)[] Stop(Point[] points)
        {
            stop = true;
            thread!.Join();
            return frames.Select(f => (f.Time, points.Count(p =>
            {
                int i = ((int)p.Y - area.Y) * area.Width * 4 + ((int)p.X - area.X) * 4;
                return !(f.Pixels[i] > 235 && f.Pixels[i + 1] < 20 && f.Pixels[i + 2] > 235);
            }) / (double)points.Length)).ToArray();
        }
    }

    private static async Task CheckFrames()
    {
        var library = Library.Starter();
        var wheel = new WheelWindow(() => library) { SaveSelection = _ => "unexpected", UpdateEntry = item => { library = library.Upsert(item); return null; } };
        wheel.Dial.ToolsEnabled = true;
        var handle = new WindowInteropHelper(wheel).EnsureHandle();
        wheel.Prepare();
        var original = await WindowsClipboard.SaveAsync(handle) ?? throw new InvalidOperationException("Clipboard is busy. Nothing changed.");
        if (!original.Restorable) throw new InvalidOperationException("The clipboard holds data this test cannot put back. Nothing changed.");
        var pointer = System.Windows.Forms.Cursor.Position;
        var screen = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        using var pad = Process.Start(Self("--backdrop"))!;
        int problems = 0;
        Point[] Ring(double radius, double from = 0, double to = 360) => Enumerable.Range(0, 60).Select(i => from + (to - from) * i / 60)
            .Select(a => wheel.Dial.PointToScreen(Wheel.Polar(a, radius))).ToArray();
        System.Drawing.Rectangle Around()
        {
            var at = System.Windows.Forms.Cursor.Position;
            return System.Drawing.Rectangle.Intersect(screen, new(at.X - 700, at.Y - 300, 1400, 600));
        }
        void Report(string name, (double Time, double Share)[] frames, bool bad)
        {
            if (bad) problems++;
            Console.WriteLine($"{(bad ? "FAIL" : "PASS")}  {name}: {frames.Length} frames, covered {frames.Min(x => x.Share):P0}–{frames.Max(x => x.Share):P0}" +
                (bad ? "  [" + string.Join(" ", frames.Select(x => $"{x.Time:0}:{x.Share:P0}").Take(14)) + "]" : ""));
        }
        try
        {
            var window = (nint)long.Parse((await pad.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(6)))!);
            var expected = new PasteTarget(window, window, (uint)pad.Id);
            async Task Focus()
            {
                for (int i = 0; i < 120 && PasteTarget.Capture() != expected; i++) await Task.Delay(25);
                if (PasteTarget.Capture() != expected) throw new InvalidOperationException("The test window is not foreground. Stopped.");
            }
            if (PasteTarget.Capture() != expected) expected.Restore();
            await Focus();
            await Task.Delay(300);
            foreach (bool right in new[] { false, true })
            {
                string half = right ? "right half" : "left half";
                SetCursorPos(screen.Left + screen.Width * (right ? 68 : 32) / 100, screen.Top + screen.Height / 2);
                await wheel.InvokeAsync(Shortcut.Default);
                await wheel.Choose(1);
                await Task.Delay(300);
                foreach (string action in new[] { "Ctrl+click", "close the panel", "the plus", "close the save panel" })
                {
                    var ring = Ring(150);
                    var recorder = new Recorder(Around());
                    recorder.Start();
                    await Task.Delay(60);
                    if (action == "Ctrl+click") await wheel.Choose(MenuModel.Leaf(1, 0), edit: true);
                    else if (action == "the plus") await wheel.Choose(MenuModel.CaptureSelection);
                    else if (wheel.Edit != null) wheel.Edit.CancelButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    else wheel.Quick!.CloseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    await Task.Delay(250);
                    var frames = recorder.Stop(ring);
                    Report($"{action}, {half}", frames, frames.Any(x => x.Share < .97));
                }
                if (!wheel.Dial.Model.Inside) wheel.Dial.Expand(1);
                await Task.Delay(250);
                // The outer arc is open now. After reopening, no frame may show it.
                double angle = wheel.Dial.RootAngle(1);
                var arc = Ring(240, angle - 50, angle + 50);
                wheel.Dismiss();
                await Focus();
                var second = new Recorder(Around());
                second.Start();
                await wheel.InvokeAsync(Shortcut.Default);
                await Task.Delay(300);
                var opened = second.Stop(arc);
                Report($"reopening shows no old picture, {half}", opened, opened.Any(x => x.Share > .3));
                wheel.Dismiss();
                await Focus();
            }
        }
        finally
        {
            wheel.Dismiss(false);
            if (!pad.HasExited) pad.Kill();
            SetCursorPos(pointer.X, pointer.Y);
            bool back = await WindowsClipboard.RestoreAsync(handle, original, WindowsClipboard.GetClipboardSequenceNumber());
            Console.WriteLine(back ? "PASS  The original clipboard is back" : "FAIL  The original clipboard was not restored");
        }
        if (problems > 0) throw new InvalidOperationException($"{problems} actions flicker");
    }

    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EachWindow each, nint value);
    private delegate bool EachWindow(nint window, nint value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);

    private static string TitleOf(nint window) { var text = new StringBuilder(400); GetWindowText(window, text, 400); return text.ToString(); }

    // The whole path with real mouse and key events in a browser window, as in Electron programs.
    // The page and the browser profile are temporary. Every click is sent only if the wheel is under the pointer.
    private static async Task CheckBrowser(bool heavy, bool hint = false)
    {
        string browser = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
        if (!File.Exists(browser)) throw new InvalidOperationException("Microsoft Edge not found");
        string id = "cbsharp" + Guid.NewGuid().ToString("N")[..8], folder = Path.GetFullPath(Path.Combine("artifacts", id));
        Directory.CreateDirectory(folder);
        string page = Path.Combine(folder, "page.html");
        // Like a triple click, the selection of a paragraph ends at the start of the next one.
        File.WriteAllText(page, $$"""
            <!doctype html><meta charset="utf-8"><title>{{id}} loading</title>
            <body style="font:20px sans-serif;height:90vh" tabindex="0"><p id="a">запущена</p><p id="b">дальше</p>
            <div id="long" style="font-size:12px"></div>
            <script>
            if ({{(heavy ? "true" : "false")}}) long.innerHTML = Array.from({ length: 25000 }, (_, i) => `<p>Сообщение <b>${i}</b> <a href="#">ссылка</a> <code>код</code></p>`).join("");
            let got = ""; const show = () => document.title = "{{id}} got:" + got + ":";
            addEventListener("keypress", e => { got += e.key; show(); });
            addEventListener("paste", e => { got += e.clipboardData.getData("text"); show(); });
            addEventListener("keydown", e => {
              if (e.key == "F9") getSelection().removeAllRanges();
              if (e.key == "F10") getSelection().selectAllChildren(a);
              if (e.key == "F9" || e.key == "F10") e.preventDefault(); });
            addEventListener("load", () => { document.body.focus(); const r = document.createRange(); r.setStart(a.firstChild, 0); r.setEnd(b, 0);
              const s = getSelection(); s.removeAllRanges(); s.addRange(r); show(); });
            </script>
            """);
        var library = Library.Starter();
        string steps = "";
        async Task<SelectionReader.Result> Copy(PasteTarget target, Shortcut key, IntPtr owner, int limit)
        {
            var result = await SelectionReader.CopyAsync(target, key, owner, limit);
            steps += $" copy: {result.State}, {result.Text?.Length ?? 0} characters;";
            return result;
        }
        string? warning = null;
        var wheel = new WheelWindow(() => library)
        {
            Copy = Copy, Notify = message => warning = message, SaveSelection = _ => "unexpected",
            UpdateEntry = item => { library = library.Upsert(item); return null; }
        };
        wheel.Dial.ToolsEnabled = true;
        var handle = new WindowInteropHelper(wheel).EnsureHandle();
        wheel.Prepare();
        var original = await WindowsClipboard.SaveAsync(handle) ?? throw new InvalidOperationException("Clipboard is busy. Nothing changed.");
        if (!original.Restorable) throw new InvalidOperationException("The clipboard holds data this test cannot put back. Nothing changed.");
        var pointer = System.Windows.Forms.Cursor.Position;
        var start = new ProcessStartInfo(browser) { UseShellExecute = false };
        foreach (var argument in new[] { "--app=" + new Uri(page).AbsoluteUri, "--user-data-dir=" + Path.Combine(folder, "profile"), "--no-first-run",
            "--no-default-browser-check", "--disable-sync", "--disable-background-mode", "--disable-features=msEdgeStartupBoost", "--window-size=700,600", "--window-position=300,150", heavy ? "--force-renderer-accessibility" : "--new-window" }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;

        async Task<bool> Until(Func<bool> done, int milliseconds = 4000)
        {
            for (int i = 0; i < milliseconds / 20 && !done(); i++) await Task.Delay(20);
            return done();
        }
        void Require(bool condition, string message, string details = "")
        {
            if (!condition) throw new InvalidOperationException($"{message}.{details}{steps} visible: {wheel.IsVisible}, active: {wheel.IsActive}, panel: {wheel.Edit != null}, warning: {warning}");
            Console.WriteLine("PASS  " + message);
        }
        // The page writes everything it receives into its title.
        static string Received(string title) => title[(title.IndexOf("got:") + 4)..title.LastIndexOf(':')];
        void MoveTo(double angle, double radius)
        {
            var point = wheel.Dial.PointToScreen(Wheel.Polar(angle, radius));
            SetCursorPos((int)point.X, (int)point.Y);
        }
        void Button(uint flag)
        {
            if (!wheel.IsVisible || WindowFromPoint(System.Windows.Forms.Cursor.Position) != handle) throw new InvalidOperationException("The wheel is not under the pointer. Stopped without clicking.");
            mouse_event(flag, 0, 0, 0, 0);
        }
        async Task ClickEntry(bool control)
        {
            MoveTo(wheel.Dial.RootAngle(2), 110);
            Require(await Until(() => wheel.Dial.Active == 2), "Pointing at a folder opens it");
            MoveTo(wheel.Dial.ChildAngle(1), 217);
            Require(await Until(() => wheel.Dial.Hot == MenuModel.Leaf(2, 1)), "The pointer reaches the entry");
            if (!wheel.IsActive) throw new InvalidOperationException("The wheel lost focus. Stopped without pressing keys.");
            if (control) for (int i = 0; i < 4; i++) { keybd_event(0x11, 0x1D, 0, 0); await Task.Delay(30); }
            Button(2);
            await Task.Delay(35);
            if (control) { keybd_event(0x11, 0x1D, 0, 0); await Task.Delay(30); keybd_event(0x11, 0x1D, 0, 0); await Task.Delay(30); }
            Button(4);
            await Task.Delay(60);
            if (control) keybd_event(0x11, 0x1D, 2, 0);
        }
        nint window = 0;
        try
        {
            Require(await Until(() => { EnumWindows((h, _) => { if (IsWindowVisible(h) && TitleOf(h).Contains(id + " got:")) window = h; return window == 0; }, 0); return window != 0; }, 12000), "The test page is open");
            PasteTarget expected = default;
            Require(await Until(() => (expected = PasteTarget.Capture()).Window == window), "The test page has the focus");
            await Task.Delay(400);
            if (hint)
            {
                // The page has just been opened, so the browser does not describe it yet.
                foreach (bool chosen in new[] { true, true, false, true })
                {
                    if (PasteTarget.Capture() != expected) { expected.Restore(); await Until(() => PasteTarget.Capture() == expected); }
                    if (PasteTarget.Capture() != expected) throw new InvalidOperationException("The test page lost the focus. Stopped.");
                    keybd_event((byte)(chosen ? 0x79 : 0x78), 0, 0, 0); // The page selects its text on F10 and clears the selection on F9.
                    keybd_event((byte)(chosen ? 0x79 : 0x78), 0, 2, 0);
                    await Task.Delay(300);
                    var watch = Stopwatch.StartNew();
                    await wheel.InvokeAsync(Shortcut.Default);
                    Require(wheel.IsVisible, "The wheel opens");
                    var first = ((SelectionReader.Result)typeof(WheelWindow).GetField("selection", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(wheel)!).State;
                    bool shown = await Until(() => wheel.Dial.Replacing, chosen ? 4000 : 2500);
                    Require(shown == chosen, $"Text selected: {chosen}, hint: {shown} ({first} at first, {watch.ElapsedMilliseconds} ms)");
                    wheel.Dismiss();
                    await Task.Delay(200);
                }
                return;
            }
            if (heavy)
            {
                await Task.Delay(2500);
                int good = 0;
                int[] holds = [60, 60, 250, 250, 600, 600, 1200, 2500, 60, 250];
                foreach (int hold in holds)
                {
                    library = Library.Starter();
                    steps = "";
                    if (PasteTarget.Capture() != expected) { expected.Restore(); await Until(() => PasteTarget.Capture() == expected); }
                    if (PasteTarget.Capture() != expected) throw new InvalidOperationException("The test page lost the focus. Stopped.");
                    var area = System.Windows.Forms.Screen.FromPoint(pointer).WorkingArea;
                    SetCursorPos(area.Left + area.Width / 2, area.Top + area.Height / 2);
                    var watch = Stopwatch.StartNew();
                    await wheel.InvokeAsync(Shortcut.Default);
                    long opening = watch.ElapsedMilliseconds;
                    var first = ((SelectionReader.Result)typeof(WheelWindow).GetField("selection", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(wheel)!).State;
                    wheel.Dial.Expand(2);
                    MoveTo(wheel.Dial.ChildAngle(1), 217);
                    await Until(() => wheel.Dial.Hot == MenuModel.Leaf(2, 1));
                    if (!wheel.IsActive) { Console.WriteLine($"FAIL  hold {hold}: the wheel is not active"); wheel.Dismiss(false); continue; }
                    keybd_event(0x11, 0x1D, 0, 0); await Task.Delay(60);
                    Button(2); await Task.Delay(40); Button(4);
                    watch.Restart();
                    long shown = -1;
                    bool up = false;
                    while (watch.ElapsedMilliseconds < 5000 && (shown < 0 || !up))
                    {
                        if (!up && watch.ElapsedMilliseconds >= hold) { keybd_event(0x11, 0x1D, 2, 0); up = true; }
                        if (shown < 0 && wheel.Edit?.IsLoaded == true) shown = watch.ElapsedMilliseconds;
                        await Task.Delay(10);
                    }
                    await Task.Delay(60);
                    bool right = wheel.Edit?.BodyField.Text == "запущена" && wheel.IsActive && wheel.Edit.SaveButton.IsKeyboardFocused;
                    if (right) { keybd_event(0x0D, 0x1C, 0, 0); await Task.Delay(40); keybd_event(0x0D, 0x1C, 2, 0); right = await Until(() => wheel.Edit == null, 1000) && library.Items.Any(x => x.Body == "запущена"); }
                    if (right) good++;
                    Console.WriteLine($"{(right ? "PASS" : "FAIL")}  Ctrl held {hold} ms: wheel in {opening} ms, first answer {first}, entry in {shown} ms,{steps} text: [{wheel.Edit?.BodyField.Text}], active: {wheel.IsActive}");
                    wheel.Dismiss();
                    await Task.Delay(150);
                }
                Console.WriteLine($"{good} of {holds.Length} replacements in a long page");
                if (good != holds.Length) throw new InvalidOperationException("Ctrl+click is not reliable");
                return;
            }
            foreach (string text in new[] { "sample", "named" })
            {
                if (text == "named") library = Library.Starter() with { Items = Library.Starter().Items.Select(x => x.Body == "—" ? x with { Title = "Адрес", Example = false } : x).ToList() };
                string name = text == "named" ? "Адрес" : "запущена", before = TitleOf(window);
                var screen = System.Windows.Forms.Screen.FromPoint(pointer).WorkingArea;
                SetCursorPos(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
                await wheel.InvokeAsync(Shortcut.Default);
                Require(wheel.IsActive, "The wheel opens over the page (" + text + ")");
                await ClickEntry(true);
                Require(await Until(() => wheel.Edit?.IsLoaded == true && wheel.IsActive), "A real Ctrl+click opens the entry");
                await Task.Delay(150);
                Require(wheel.Edit!.BodyField.Text == "запущена" && wheel.Edit.TitleField.Text == name, "It holds the text selected on the page");
                Require(wheel.Edit.SaveButton.IsKeyboardFocused, "Enter will save it");
                keybd_event(0x0D, 0x1C, 0, 0); await Task.Delay(40); keybd_event(0x0D, 0x1C, 2, 0);
                Require(await Until(() => wheel.Edit == null) && wheel.IsVisible, "Enter saves and returns to the wheel");
                var shown = wheel.Dial.Item(MenuModel.Leaf(2, 1));
                Require(shown?.Body == "запущена" && shown.Title == name && library.Items.Count(x => x.Body == "запущена") == 1, "The wheel shows the new value");
                await ClickEntry(false);
                Require(await Until(() => !wheel.IsVisible) && await Until(() => TitleOf(window) != before), "A click inserts the entry");
                await Task.Delay(200);
                string received = Received(TitleOf(window)), earlier = Received(before);
                Require(received == earlier + "запущена", "The page receives the new value, not the old one", $" received: [{received}] after [{earlier}]");
            }
            Require(warning == null, "No warnings");
        }
        finally
        {
            keybd_event(0x11, 0x1D, 2, 0);
            wheel.Dismiss(false);
            SetCursorPos(pointer.X, pointer.Y);
            if (window != 0) PostMessage(window, 0x10, 0, 0);
            // Edge may stay in the background after its window closes.
            if (!process.WaitForExit(1500)) process.Kill(true);
            bool back = await WindowsClipboard.RestoreAsync(handle, original, WindowsClipboard.GetClipboardSequenceNumber());
            Console.WriteLine(back ? "PASS  The original clipboard is back" : "FAIL  The original clipboard was not restored");
        }
    }

    // A picture must come from another program, as a real screenshot does.
    internal static int CopyPicture()
    {
        using var picture = new System.Drawing.Bitmap(40, 30);
        using (var g = System.Drawing.Graphics.FromImage(picture)) g.Clear(System.Drawing.Color.SteelBlue);
        System.Windows.Forms.Clipboard.SetDataObject(picture, true, 5, 50);
        return 0;
    }

    private static ProcessStartInfo Self(string mode)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(DirectInputChecks).Assembly.Location);
        start.ArgumentList.Add(mode);
        return start;
    }

    // Uses the real clipboard and puts the content found at the start back at the end.
    private static async Task CheckCopy()
    {
        var library = Library.Starter();
        string steps = "";
        async Task<SelectionReader.Result> Copy(PasteTarget target, Shortcut key, IntPtr owner, int limit)
        {
            var result = await SelectionReader.CopyAsync(target, key, owner, limit);
            steps += $" copy: {result.State}, {result.Text?.Length ?? 0} characters;";
            return result;
        }
        var wheel = new WheelWindow(() => library) { Copy = Copy, SaveSelection = _ => "unexpected", UpdateEntry = item => { library = library.Upsert(item); return null; } };
        wheel.Dial.ToolsEnabled = true;
        var handle = new WindowInteropHelper(wheel).EnsureHandle();
        wheel.Prepare();
        var original = await WindowsClipboard.SaveAsync(handle) ?? throw new InvalidOperationException("Clipboard is busy. Nothing changed.");
        if (!original.Restorable) throw new InvalidOperationException("The clipboard holds data this test cannot put back. Nothing changed.");
        using var pad = Process.Start(Self("--copy-pad")) ?? throw new InvalidOperationException("No child process");
        try
        {
            string? value = await pad.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(6));
            var expected = new PasteTarget((nint)long.Parse(value!), (nint)long.Parse(value!), (uint)pad.Id);
            if (PasteTarget.Capture() != expected) expected.Restore();
            for (int i = 0; i < 160 && PasteTarget.Capture() != expected; i++) await Task.Delay(25);
            if (PasteTarget.Capture() != expected) throw new InvalidOperationException("Test window is not foreground. Stopped.");
            foreach (string kind in new[] { "current content", "text", "picture" })
            {
                if (kind == "text") Clipboard.SetText("Прежний текст");
                if (kind == "picture")
                    using (var painter = Process.Start(Self("--copy-picture"))!) await painter.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
                string before = await Digest();
                if (kind != "current content" && before.Length == 0) throw new InvalidOperationException("Nothing to restore: " + kind);
                await wheel.InvokeAsync(Shortcut.Default);
                if (!wheel.IsActive || wheel.Dial.Selected) throw new InvalidOperationException("The wheel is not active or the test window exposed text");
                await wheel.Choose(1);
                var watch = Stopwatch.StartNew();
                int slot = MenuModel.Leaf(1, 0);
                await wheel.Choose(slot, edit: true);
                watch.Stop();
                if (wheel.Edit?.BodyField.Text.ReplaceLineEndings() != Sample.ReplaceLineEndings() || !wheel.IsActive) throw new InvalidOperationException($"Ctrl+click did not fill in the selection ({kind}).{steps} active: {wheel.IsActive}, open: {wheel.IsVisible}, panel: {wheel.Edit != null}");
                string after = await Digest();
                if (before != after) throw new InvalidOperationException($"Clipboard not restored ({kind}): {before} / {after}");
                wheel.Dismiss();
                for (int i = 0; i < 80 && PasteTarget.Capture() != expected; i++) await Task.Delay(25);
                await wheel.InvokeAsync(Shortcut.Default);
                await wheel.Choose(MenuModel.CaptureSelection);
                if (wheel.Quick == null || !wheel.IsActive || await Digest() != before) throw new InvalidOperationException("The plus did not open the save panel with the copied text, or the clipboard changed." + steps);
                wheel.Dismiss();
                for (int i = 0; i < 80 && PasteTarget.Capture() != expected; i++) await Task.Delay(25);
                Console.WriteLine($"PASS  Ctrl+click and the plus take the selection without questions, clipboard restored ({kind}, {watch.ElapsedMilliseconds} ms)");
            }
        }
        finally
        {
            if (!pad.HasExited) pad.Kill();
            bool back = await WindowsClipboard.RestoreAsync(handle, original, WindowsClipboard.GetClipboardSequenceNumber());
            Console.WriteLine(back ? "PASS  The original clipboard is back" : "FAIL  The original clipboard was not restored");
        }

        async Task<string> Digest()
        {
            var saved = await WindowsClipboard.SaveAsync(handle) ?? throw new InvalidOperationException("Clipboard is busy");
            // Only the history marker may be added. Never print the content itself.
            return string.Join(' ', saved.Parts.Where(x => x.Data.Length != 4).OrderBy(x => x.Format)
                .Select(x => x.Format + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(x.Data))[..12]));
        }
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
                var choose = (Button)row.Children[^1];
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
        if (wheel.Quick != null || !wheel.Dial.Selected) throw new InvalidOperationException("Selected text was not captured or the panel opened by itself");
        await wheel.Choose(MenuModel.CaptureSelection);
        if (wheel.Quick?.Filter.IsKeyboardFocused != true) throw new InvalidOperationException("The plus did not open the save panel");
        Console.WriteLine("PASS  Captured child selection, opened the save panel on request");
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
