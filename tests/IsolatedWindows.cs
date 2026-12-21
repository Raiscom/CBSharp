using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CBSharp.Tests;

// Run as a separate process. No window is shown on the interactive desktop.
// Test clipboard access is forbidden unless both the station and desktop are verified.
internal static class IsolatedWindows
{
    // Checks availability only. This probe never simulates a keystroke.
    internal static int CheckShortcut(char key = 'V', bool control = true)
    {
        const int probeId = 0x4C3;
        string name = key == ' ' ? "Space" : key.ToString();
        name = (control ? "Ctrl+Alt+" : "Alt+") + name;
        if (RegisterHotKey(0, probeId, control ? 0x4003u : 0x4001u, key))
        {
            UnregisterHotKey(0, probeId);
            Console.WriteLine($"{name} is free.");
            return 1;
        }
        int error = Marshal.GetLastWin32Error();
        if (error != 1409) throw new Win32Exception(error);
        Console.WriteLine($"{name} registered in this Windows session (ERROR_HOTKEY_ALREADY_REGISTERED).");
        return 0;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);

    internal static int Run()
    {
        string id = "CBSharpTest" + Guid.NewGuid().ToString("N");
        // A null name can resolve to the logon session's existing station.
        // Always request a unique, new, non-interactive station (CWF_CREATE_ONLY).
        IntPtr station = CreateWindowStation(id, 1, 0x02000000, IntPtr.Zero);
        bool privateClipboard = station != IntPtr.Zero && SetProcessWindowStation(station);
        if (!privateClipboard) Console.WriteLine($"INFO  No private window station ({(station == IntPtr.Zero ? "create" : "select")} {Marshal.GetLastWin32Error()}). Using in-memory clipboard.");
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                IntPtr desktop = CreateDesktop(id, null, IntPtr.Zero, 0, 0x02000000, IntPtr.Zero);
                if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                VerifyIsolation(id, privateClipboard);
                TestPanel(id, privateClipboard);
            }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(15000)) throw new TimeoutException("Test window did not finish in time.");
        if (error != null) throw new InvalidOperationException("Native integration tests failed", error);
        return 0;
    }

    private static void VerifyIsolation(string id, bool privateClipboard)
    {
        var station = new StringBuilder(256);
        var desktop = new StringBuilder(256);
        if ((privateClipboard && (!GetUserObjectInformation(GetProcessWindowStation(), 2, station, 512, out _) ||
            !station.ToString().Equals(id, StringComparison.OrdinalIgnoreCase))) ||
            !GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, desktop, 512, out _) ||
            desktop.ToString() != id)
            throw new InvalidOperationException("Clipboard isolation unavailable, stopping.");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
        Console.WriteLine("PASS  " + message);
    }

    private static void TestPanel(string id, bool privateClipboard)
    {
        var app = new App();
        app.InitializeComponent();
        var store = new LibraryStore(Path.Combine(AppContext.BaseDirectory, id));
        var library = store.Load(out _);
        string? copied = null;
        bool copyOnly = false;
        var window = new WheelWindow(() => library)
        {
            Insert = (_, _, entry, only, settings) =>
            {
                Check(settings.ExcludeFromHistory && settings.DirectInput, "Direct input and history exclusion enabled by default");
                copied = entry.Body;
                copyOnly = only;
                return System.Threading.Tasks.Task.FromResult<string?>(null);
            }
        };
        var handle = new WindowInteropHelper(window).EnsureHandle();
        window.Prepare();
        Check(!window.IsVisible && window.Dial.Used == 3, "Prepare without showing or activating the popup");
        Check(window.FocusVisualStyle == null && ((Viewbox)window.Content).FocusVisualStyle == null &&
              window.Dial.FocusVisualStyle == null && window.Dial.Focusable, "No rectangular keyboard focus visual, keyboard navigation stays enabled");
        using var hotkey = new Hotkey(handle, window.Toggle);
        var firstKey = new Shortcut(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, Key.F7);
        Check(hotkey.TryChange(firstKey, () => true), "Register global shortcut");
        var alternative = firstKey with { Key = Key.F8 };
        Check(!hotkey.TryChange(alternative, () => false) && hotkey.Active == firstKey, "Registration rollback");
        using var otherWindow = new HwndSource(new HwndSourceParameters("CBSharp hotkey conflict"));
        using (var other = new Hotkey(otherWindow.Handle, () => { }))
        {
            Check(other.TryChange(alternative, () => true), "Released failed registration");
            Check(!hotkey.TryChange(alternative, () => true) && hotkey.Active == firstKey, "Report conflict, keep old key");
        }
        Check(hotkey.TryChange(alternative, () => true), "Shortcut replacement");
        SendMessage(handle, 0x0312, 0x411, 0);
        Check(window.IsVisible, "WM_HOTKEY opens the panel");
        window.Hide();
        if (privateClipboard)
        {
            VerifyIsolation(id, true);
            const string sample = "Тест 📌\r\nстрока два  ";
            var stamp = WindowsClipboard.CopyAsync(handle, sample, true).GetAwaiter().GetResult();
            Check(stamp.HasValue && stamp.Value.IsCurrent, "Stable sequence and ownership after CloseClipboard");
            Check(Clipboard.GetText() == sample, "Native Windows Unicode roundtrip");
            Check(Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing"), "Windows history exclusion marker");
            WindowsClipboard.CopyAsync(handle, sample, false).GetAwaiter().GetResult();
            Check(!stamp!.Value.IsCurrent, "Reject stale data after next copy");
            Check(!Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing"), "Optional history");
        }
        static void Pump(int milliseconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        // The isolated desktop has no interactive foreground. Pump after hiding, then
        // test the hover timer with an explicit position rather than the system cursor.
        Pump(120);
        window.PointAt(Wheel.Polar(0, 110));
        Pump(340);
        Check(window.Dial.Active == 0 && copied == null, "Pointer hover opens a folder without inserting");
        window.PointAt(Wheel.Polar(0, 169));
        Check(window.Dial.Active == 0, "Folder remains open in the gap");
        window.Dial.Reset(library);
        window.PointAt(Wheel.Polar(120, 110));
        window.PointAt(Wheel.Polar(120, 210));
        Check(window.Dial.Active == 1 && window.Dial.Hot == MenuModel.Leaf(1, 1) && copied == null,
            "Fast outward motion opens the intended folder without clicking");
        window.Dial.Reset(library);
        window.PointAt(Wheel.Polar(120, 110));
        window.PointAt(Wheel.Polar(240, 216));
        Check(!window.Dial.Model.Inside, "Moving to another sector cancels the pending expansion");
        Console.WriteLine($"INFO  WPF client animations enabled: {SystemParameters.ClientAreaAnimation}");
        for (int repeat = 0; repeat < 3; repeat++)
        {
            window.Open();
            Pump(25);
            Check(!SystemParameters.ClientAreaAnimation || window.Dial.Opening, "Opening animation on invocation " + repeat);
            window.BeginPress(1, MouseButton.Left);
            window.EndPress(1, MouseButton.Left).GetAwaiter().GetResult();
            Pump(25);
            Check(!SystemParameters.ClientAreaAnimation || window.Dial.Expanding, "Quick release preserves the expansion " + repeat);
            window.Dial.Expand(1, true);
            Pump(180);
            Check(!window.Dial.Expanding && !window.Dial.Opening && window.Dial.Active == 1, "Animation completes " + repeat);
            window.Dismiss();
        }
        window.Open();
        window.BeginPress(0, MouseButton.Left);
        window.Dismiss();
        Check(!window.Dial.Expanding && !window.Dial.Opening, "Immediate dismissal releases animation clocks");
        window.Open();
        window.Choose(0).GetAwaiter().GetResult();
        window.Choose(MenuModel.Leaf(0, 0)).GetAwaiter().GetResult();
        Check(!window.IsVisible && !copyOnly && copied == library.Items[0].Body, "Left choice automatically requests paste and hides wheel");
        window.Open();
        window.Choose(2).GetAwaiter().GetResult();
        window.Choose(MenuModel.Leaf(2, 0), true).GetAwaiter().GetResult();
        Check(!window.IsVisible && copyOnly && copied == library.Items[2].Body, "Right choice copies only");
        window.Open();
        window.BeginPress(1, MouseButton.Left);
        Check(window.Dial.Active == 1, "Press opens the folder immediately");
        window.EndPress(MenuModel.Leaf(1, 0), MouseButton.Left).GetAwaiter().GetResult();
        Check(!window.IsVisible && !copyOnly && copied == library.Items[1].Body, "Drag from folder to greeting inserts once");
        window.Open();
        window.BeginPress(0, MouseButton.Left);
        window.EndPress(MenuModel.Leaf(2, 0), MouseButton.Left).GetAwaiter().GetResult();
        Check(window.IsVisible && copied == library.Items[1].Body, "Releasing over a different branch never sends text");
        window.Dismiss();
        window.Open();
        bool managing = false;
        window.Manage = add => managing = !add;
        window.Choose(MenuModel.Manage).GetAwaiter().GetResult();
        Check(!window.IsVisible && managing, "Hub opens manager");
        window.SwitchLayout = value => { library = library with { Layout = value }; return true; };
        window.Open();
        window.CycleLayout();
        Check(window.Dial.IsMap && window.Width > window.Height, "Switch visible window to map");
        window.Choose(MenuModel.Leaf(1, 1)).GetAwaiter().GetResult();
        Check(copied == library.Items[4].Body && !copyOnly && !window.IsVisible, "Map entry requests automatic insertion");
        Clip? previewed = null;
        window.Open(preview: item => previewed = item);
        window.Choose(MenuModel.Leaf(1, 0)).GetAwaiter().GetResult();
        Check(previewed == library.Items[1] && copied == library.Items[4].Body, "Editor preview does not touch clipboard or paste");
        var edit = CreateWindowEx(0, "EDIT", "before after", 0x40000000 | 4 | 0x40, 1, 1, 320, 100, handle, 0, 0, 0);
        Check(edit != IntPtr.Zero, "Private native edit created");
        SendMessage(edit, 0x00B1, 7, 7);
        Check(PasteTarget.ReplaceInEdit(edit, 0, "bad") == PasteTarget.EditResult.Rejected, "Refuse mismatching target");
        Check(PasteTarget.ReplaceInEdit(edit, (uint)Environment.ProcessId, "тест ") == PasteTarget.EditResult.Done, "Insert at the selection");
        var buffer = new StringBuilder(128);
        GetWindowText(edit, buffer, buffer.Capacity);
        Check(buffer.ToString() == "before тест after", "Real native edit content matches");
        SendMessage(edit, 0x00B1, 7, 11);
        Check(PasteTarget.ReplaceInEdit(edit, (uint)Environment.ProcessId, "новый текст") == PasteTarget.EditResult.Done, "Replace selected text");
        GetWindowText(edit, buffer, buffer.Capacity);
        Check(buffer.ToString() == "before новый текст after", "Native selection was replaced");
        SendMessage(edit, 0x00C5, 2, 0);
        Check(PasteTarget.ReplaceInEdit(edit, (uint)Environment.ProcessId, "x") == PasteTarget.EditResult.Rejected, "Detect full native field instead of reporting success");
        DestroyWindow(edit);
        Check(default(PasteTarget).Paste(new(handle, 1)) == PasteTarget.InputResult.FocusChanged, "No paste without target");
        Check(default(PasteTarget).TypeLine("тест") == PasteTarget.InputResult.FocusChanged, "No typing without target");
        Check(hotkey.Active == alternative, "Hotkey retained while hidden");
        var editor = new MainWindow(Library.Starter(), store);
        var menu = new TrayPanel(editor);
        menu.ShowNearPointer();
        Pump(60);
        Check(menu.IsVisible && !menu.ShowInTaskbar && menu.Width < 340, "Compact custom tray menu opens");
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click(menu.Map);
        Check(editor.Data.Layout == MenuLayout.Map && store.Load(out _).Layout == MenuLayout.Map, "Tray changes menu layout");
        Click(menu.OpenButton);
        Pump(80);
        Check(!menu.IsVisible && editor.IsVisible, "Tray opens editor and dismisses itself");
        Click(editor.FolderButton);
        Pump(100);
        var picker = editor.VisiblePicker;
        Check(picker != null && picker.Options.Items.Count == 3, "Custom folder popup opens");
        var second = (FolderPicker.Option)picker!.Options.Items[1];
        picker.SelectedFolder!(second);
        Check(editor.GroupField.Text == second.Folder && editor.VisiblePicker == null, "Folder selected and popup dismissed");
        editor.GroupField.Text = editor.Data.Items[0].Group;
        Click(editor.FilterButton);
        Pump(90);
        var filter = editor.VisiblePicker!;
        Check(filter.Options.Items.Count == 5, "Custom folder filter opens");
        filter.SelectedFolder!((FolderPicker.Option)filter.Options.Items[3]);
        Check(editor.Entries.Items.Count == 3 && editor.VisiblePicker == null, "Folder filter updates editor");
        Click(editor.AppearanceToggle);
        void Customize(bool apply)
        {
            bool visible = false;
            editor.Dispatcher.InvokeAsync(() =>
            {
                var colors = editor.OwnedWindows.OfType<PaletteWindow>().Single();
                visible = colors.IsVisible && !editor.CanSummon && colors.ColorPad.ActualWidth > 200;
                Click(colors.CoreButton);
                colors.Hex.Text = "#AC69CA";
                if (apply) Click(colors.ApplyButton);
                else colors.DialogResult = false;
            }, DispatcherPriority.ApplicationIdle);
            Click(editor.EditColors);
            Check(visible && editor.CanSummon, "Owned color picker suspends hotkey actions until closed");
        }
        Customize(false);
        Check(store.Load(out _).Custom == null && editor.Data.Palette == Palette.Iris, "Cancel leaves the saved palette unchanged");
        Customize(true);
        Check(store.Load(out _).Custom?.Core == "#AC69CA" && editor.Data.Palette == Palette.Custom, "Apply custom color from modal picker");
        library = editor.Data;
        window.Open();
        Pump(80);
        Check(window.Dial.IsMap && window.Dial.Scheme.Source?.Core == "#AC69CA", "Live map uses custom colors after saving");
        window.Dismiss(false);
        editor.Hide();
        using var safe = new VaultStore(store.Folder);
        var dialog = new VaultWindow(safe, 60, false, "example-text");
        dialog.Show();
        Pump(80);
        Check(dialog.LoginView.IsVisible && !dialog.AddView.IsVisible &&
              dialog.NameField.Text.Length == 0, "Quick save opens the vault login without a visible secret");
        dialog.Master.Password = "demo value for disposable vault";
        dialog.Again.Password = dialog.Master.Password;
        // The helper uses Dispatcher.PushFrame only inside Pump. Dispatch
        // this async event as WPF would when handling a click in ShowDialog.
        dialog.Dispatcher.InvokeAsync(() => Click(dialog.LoginButton));
        for (int i = 0; i < 80 && !safe.Unlocked; i++) Pump(25);
        Pump(50);
        Check(safe.Unlocked && dialog.AddView.IsVisible && dialog.Value.Password == "example-text"
            && dialog.Master.Password.Length == 0 && dialog.Again.Password.Length == 0, "Login clears credentials and keeps only the pending masked selection");
        dialog.NameField.Text = "Example";
        Click(dialog.SaveButton);
        Pump(40);
        Check(!dialog.IsVisible && dialog.Value.Password.Length == 0 && safe.List().Count == 1, "Quick save closes and clears the entry form");
        var opened = new VaultWindow(safe, 60, false);
        opened.Show();
        Pump(60);
        Check(opened.Entries.Children.Count == 1 && opened.ListView.IsVisible, "Active session reopens without another prompt");
        Click(opened.SecurityButton);
        opened.EraseCheck.IsChecked = true;
        opened.EraseCount.Text = "8";
        bool confirmed = false;
        opened.Dispatcher.InvokeAsync(() =>
        {
            var prompt = opened.OwnedWindows.OfType<ConfirmWindow>().Single();
            confirmed = prompt.IsVisible;
            prompt.DialogResult = false;
        }, DispatcherPriority.ApplicationIdle);
        Click(opened.SaveSecurityButton);
        Check(confirmed && safe.EraseAfter == 0, "Canceling the separate confirmation leaves deletion disabled");
        opened.EraseCheck.IsChecked = false;
        Click(opened.SaveSecurityButton);
        Click(opened.NewButton);
        opened.NameField.Text = "New draft";
        opened.Value.Password = "disposable example";
        Click(opened.LockButton);
        Pump(60);
        Check(!safe.Unlocked && opened.LoginView.IsVisible && opened.Entries.Children.Count == 0 &&
            opened.NameField.Text.Length == 0 && opened.Value.Password.Length == 0, "Locking removes names and unsaved draft from the window");
        opened.Close();
        GC.KeepAlive(app);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowStation(string? name, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetProcessWindowStation(IntPtr station);
    [DllImport("user32.dll")] private static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, string? device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder buffer, int bytes, out int needed);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int message, nint id, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint ex, string type, string name, uint style, int x, int y, int width, int height, IntPtr parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
}
