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
        SelectionReader.Result answer = default;
        int requests = 0;
        bool? noticed = false;
        var window = new WheelWindow(() => library)
        {
            Notice = _ => System.Threading.Tasks.Task.FromResult(noticed),
            Copy = (_, _, _, _) => { requests++; return System.Threading.Tasks.Task.FromResult(answer); },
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
            var saved = WindowsClipboard.SaveAsync(handle).GetAwaiter().GetResult()!;
            WindowsClipboard.CopyAsync(handle, "другое", false).GetAwaiter().GetResult();
            Check(WindowsClipboard.RestoreAsync(handle, saved, WindowsClipboard.GetClipboardSequenceNumber()).GetAwaiter().GetResult() &&
                Clipboard.GetText() == sample, "The previous clipboard content comes back");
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
        library = library with { Layout = MenuLayout.Folders };
        string? inserted = copied;
        var kept = library;
        window.UpdateEntry = item => { library = library.Upsert(item); return null; };
        window.SaveSelection = _ => "unexpected";
        int leaf = MenuModel.Leaf(1, 1);
        window.Open();
        window.Choose(1).GetAwaiter().GetResult();
        var entry = window.Dial.Item(leaf)!;
        // The wheel must stay where it is while a panel opens or closes.
        Point Spot() => window.Dial.PointToScreen(new Point(Wheel.Center, Wheel.Center));
        var plain = Spot();
        window.Choose(leaf, edit: true).GetAwaiter().GetResult();
        Pump(60);
        Check(window.IsVisible && window.Edit?.BodyField.Text == entry.Body && window.Edit.IsVisible && Spot() == plain && copied == inserted, "Ctrl+click edits the entry beside the wheel");
        window.Edit!.BodyField.Text = "Новое значение";
        Click(window.Edit.SaveButton);
        Pump(60);
        Check(window.IsVisible && window.Edit == null && Spot() == plain && window.Dial.Item(window.Dial.Hot)?.Body == "Новое значение", "After saving the wheel shows the new value");
        window.Choose(window.Dial.Hot).GetAwaiter().GetResult();
        Check(copied == "Новое значение" && !window.IsVisible, "The new value is inserted at once");
        window.Open();
        window.Choose(1).GetAwaiter().GetResult();
        window.BeginPress(leaf, MouseButton.Left);
        for (int i = 0; i < 3; i++)
            window.Dial.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.LeftCtrl) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        window.EndPress(leaf, MouseButton.Left, true).GetAwaiter().GetResult();
        Check(window.IsVisible && window.Edit != null, "A repeating Ctrl key does not cancel Ctrl+click");
        window.Dismiss();
        var silent = new PasteTarget(1, 1, 1); // Stands for a program that does not expose its selection.
        void AskFor(SelectionReader.Result reply, SelectionReader.Status first = SelectionReader.Status.Unsupported)
        {
            answer = reply;
            window.Open(silent, selected: new(first));
            window.Choose(1).GetAwaiter().GetResult();
            window.Choose(leaf, edit: true).GetAwaiter().GetResult();
        }
        foreach (bool? later in new bool?[] { null, false, true })
        {
            noticed = later;
            window.Open(silent, selected: new(SelectionReader.Status.Unsupported));
            Check(!window.Dial.Replacing, "No hint while it is unknown whether text is selected");
            Pump(later == true ? 260 : 700);
            Check(window.Dial.Replacing == (later == true) && window.Dial.Selected == false, "The hint follows the late answer of the program: " + (later?.ToString() ?? "none"));
            window.Dismiss();
            Check(!window.Dial.Replacing, "The late answer is forgotten when the wheel closes");
        }
        noticed = true;
        window.Open(silent, selected: new(SelectionReader.Status.Unsupported));
        window.Dismiss();
        window.Open();
        Pump(260);
        Check(!window.Dial.Replacing, "A late answer never belongs to the next wheel");
        window.Dismiss();
        noticed = false;
        window.Open(silent, selected: new(SelectionReader.Status.Empty));
        Check(!window.Dial.Replacing, "No hint if nothing is selected");
        window.Dismiss();
        AskFor(SelectionReader.Validate("Скопировано") with { Copied = true });
        Check(requests == 1 && window.IsVisible && window.Edit?.BodyField.Text == "Скопировано" && window.Edit.Item.Id == entry.Id, "Ctrl+click asks the program for a copy and fills it in");
        window.Dismiss();
        string savedText = library.Items.First(x => x.Id == entry.Id).Body;
        AskFor(SelectionReader.Validate("Абзац целиком\r\n") with { Copied = true });
        Check(requests == 2 && window.Edit?.BodyField.Text == "Абзац целиком", "A paragraph selected with a triple click is used without the line break");
        window.Dismiss();
        AskFor(SelectionReader.Validate("строка под курсором\r\n") with { Copied = true, Line = true });
        Check(requests == 3 && window.Edit?.BodyField.Text == savedText, "A whole line copied by a code editor is not a selection");
        window.Dismiss();
        AskFor(new(SelectionReader.Status.Empty));
        Check(requests == 4 && window.Edit?.BodyField.Text == savedText, "Without a selection the saved text opens");
        window.Dismiss();
        AskFor(new(SelectionReader.Status.Changed));
        Check(requests == 5 && !window.IsVisible, "Nothing opens after switching to another program");
        foreach (var first in new[] { SelectionReader.Status.Empty, SelectionReader.Status.Unavailable, SelectionReader.Status.Changed })
        {
            AskFor(SelectionReader.Validate("Скопировано") with { Copied = true }, first);
            Check(window.Edit?.BodyField.Text == "Скопировано", "A copy is requested when the program answered: " + first);
            window.Dismiss();
        }
        requests = 5;
        answer = SelectionReader.Validate("Из программы") with { Copied = true };
        window.Open(silent, selected: new(SelectionReader.Status.Unsupported));
        window.Choose(MenuModel.CaptureSelection).GetAwaiter().GetResult();
        Check(requests == 6 && window.IsVisible && window.Quick?.Filter.IsKeyboardFocused == true, "The plus opens the save panel without a question");
        window.Dismiss();
        window.Open();
        window.OpenEdit(library.Items[0]);
        window.Edit!.BodyField.Text = "Не успел сохранить";
        window.Dismiss(false);
        Check(window.Edit == null && library.Items[0] == kept.Items[0], "Closing the wheel does not save the edit");
        window.Open();
        window.OpenEdit(library.Items[0]);
        Check(window.Edit!.BodyField.Text == "Не успел сохранить" && window.Edit.Note.Visibility == Visibility.Visible, "The unsaved text returns the next time");
        Click(window.Edit.CancelButton);
        window.OpenEdit(library.Items[0]);
        Check(window.IsVisible && window.Edit!.BodyField.Text == kept.Items[0].Body, "Cancel discards it");
        window.Dismiss();
        window.Open(selected: SelectionReader.Validate("Выделенный текст"));
        Pump(40);
        Check(window.Quick == null && window.Dial.Selected && Spot() == plain, "Selected text does not open the save panel by itself");
        Check(window.Dial.Replacing && window.Dial.HintSide == -1, "Selected text shows the Ctrl hint");
        window.Choose(MenuModel.CaptureSelection).GetAwaiter().GetResult();
        Check(window.Quick?.Filter.IsKeyboardFocused == true && Spot() == plain, "The plus opens it ready for typing");
        Click(window.Quick!.CloseButton);
        Check(window.Quick == null && window.IsVisible && Spot() == plain && window.Dial.Replacing, "Closing the panel returns to the wheel");
        window.OpenEdit(library.Items[0]);
        Check(!window.Dial.Replacing, "The hint gives way to the open entry");
        Check(window.Edit?.BodyField.Text == "Выделенный текст" && window.Edit.SaveButton.IsKeyboardFocused, "Ctrl+click fills in the selected text at once, Enter saves it");
        Click(window.Edit!.RevertButton);
        Check(window.Edit.BodyField.Text == kept.Items[0].Body && window.Edit.TitleField.Text == kept.Items[0].Title && !window.Edit.Changed && window.Edit.BodyField.IsKeyboardFocused, "The saved text can be edited instead");
        Click(window.Edit.CancelButton);
        window.Choose(MenuModel.CaptureSelection).GetAwaiter().GetResult();
        Click(window.Quick!.UpdateButton);
        Check(window.Quick == null && window.Dial.Prompt != null && window.IsVisible, "Choose which entry to update");
        window.Choose(0).GetAwaiter().GetResult();
        window.Choose(MenuModel.Leaf(0, 0)).GetAwaiter().GetResult();
        Check(window.Edit?.BodyField.Text == "Выделенный текст" && copied == "Новое значение", "A click fills in the selected text and does not insert");
        window.Choose(MenuModel.Leaf(0, 1)).GetAwaiter().GetResult();
        Check(window.Edit?.Item.Id != library.Items[0].Id && window.Edit?.BodyField.Text == "Выделенный текст", "Another click changes the entry to update");
        window.Edit!.Save();
        Check(window.Dial.Prompt == null && library.Items.Count(x => x.Body == "Выделенный текст") == 1 && library.Items.Count == kept.Items.Count, "Replace exactly one entry");
        window.Dismiss();
        Check(!window.Dial.Selected, "The selection is forgotten when the wheel closes");
        window.Open(selected: SelectionReader.Validate("Другой текст"));
        window.Choose(MenuModel.CaptureSelection).GetAwaiter().GetResult();
        Click(window.Quick!.UpdateButton);
        window.Choose(MenuModel.Manage).GetAwaiter().GetResult();
        Check(window.IsVisible && window.Dial.Prompt == null && library.Items.All(x => x.Body != "Другой текст"), "The hub cancels the update");
        window.Dismiss();
        library = kept with { Layout = MenuLayout.Map };
        copied = inserted;
        Clip? previewed = null;
        // Windows may refuse to activate the wheel, and then no Deactivated event follows a click elsewhere.
        var input = new OutsideWatch.State();
        window.Outside.Read = () => input;
        window.Open();
        Pump(100);
        input = new(true, true, false);
        Pump(100);
        Check(window.IsVisible, "A press inside the wheel keeps it open");
        input = new(true, false, false);
        Pump(100);
        Check(window.IsVisible, "Dragging outside with the button held keeps it open");
        input = default;
        Pump(100);
        input = new(true, false, false);
        Pump(100);
        Check(!window.IsVisible, "A click outside closes the wheel without relying on activation");
        window.Open();
        Pump(100);
        Check(window.IsVisible, "A button held since before opening does not close the wheel");
        input = default;
        Pump(100);
        Check(window.IsVisible, "Releasing that button does not close it either");
        window.Dismiss();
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
        string startupKey = @"Software\" + id;
        var editor = new MainWindow(Library.Starter() with { Shortcut = alternative }, store)
        {
            Hotkey = hotkey, Startup = new Autostart(@"C:\CB\CBSharp.exe", startupKey)
        };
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
        try
        {
            editor.ShowPreferences();
            Check(editor.StartupField.IsChecked == false, "Startup option is off by default");
            editor.StartupField.IsChecked = true;
            Check(!editor.Startup.Enabled, "Startup changes only after saving the settings");
            Click(editor.SaveSettingsButton);
            Check(editor.Startup.Enabled && !editor.Preferences.IsVisible, "Save the startup option");
            editor.ShowPreferences();
            Check(editor.StartupField.IsChecked == true, "Startup option shows the saved state");
            editor.StartupField.IsChecked = false;
            Click(editor.SaveSettingsButton);
            Check(!editor.Startup.Enabled, "Turn startup off from the settings");
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(startupKey, false); }
        editor.PreviewEntry(editor.Data.Items[1]);
        var original = editor.Data.Items.ToList();
        void Confirmed(Action open)
        {
            editor.Dispatcher.InvokeAsync(() => editor.OwnedWindows.OfType<ConfirmWindow>().Single().DialogResult = true, DispatcherPriority.ApplicationIdle);
            open();
        }
        Confirmed(() => Click(editor.DeleteButton));
        Check(editor.Data.Items.Count == 8 && editor.UndoButton.IsVisible && editor.NameField.Text == original[2].Title, "Deleting offers to undo and selects the next entry");
        Click(editor.UndoButton);
        Check(editor.Data.Items.SequenceEqual(original) && store.Load(out _).Items.SequenceEqual(original) &&
            editor.NameField.Text == original[1].Title && !editor.UndoButton.IsVisible, "Undo puts the entry back and opens it");
        Confirmed(() => Click(editor.DeleteButton));
        editor.BodyField.Text = "Незавершённый текст";
        editor.Undo();
        Check(editor.Data.Items.SequenceEqual(original) && editor.BodyField.Text == "Незавершённый текст" && editor.NameField.Text == original[2].Title,
            "Undo keeps an unfinished draft of another entry");
        editor.BodyField.Text = original[2].Body;
        editor.ShowPreferences();
        Confirmed(() => Click(editor.ClearExamples));
        Check(editor.Data.Items.Count == 0 && editor.UndoButton.IsVisible && !editor.ClearExamples.IsVisible, "Removing the examples can be undone");
        Click(editor.UndoButton);
        Check(editor.Data.Items.SequenceEqual(original) && editor.Preferences.IsVisible && editor.ClearExamples.Visibility == Visibility.Visible, "All examples return in the same order");
        editor.Undo();
        Check(editor.Data.Items.SequenceEqual(original), "A second undo does nothing");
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
        var timed = new VaultWindow(safe, 60, false) { SaveSession = editor.SaveVaultSession };
        timed.Show();
        Pump(40);
        Click(timed.ClockButton);
        Check(safe.Unlocked && timed.SecurityView.IsVisible && timed.Session.TryRead(out long shown) && shown == safe.SessionSeconds, "Clicking the time opens its setting");
        timed.Session.Set(0);
        Click(timed.SaveSecurityButton);
        Check(timed.SecurityView.IsVisible && timed.Warning.IsVisible && safe.SessionSeconds == 120, "The vault cannot stay open forever");
        timed.Session.Set(600);
        Click(timed.SaveSecurityButton);
        Check(timed.ListView.IsVisible && safe.SessionSeconds == 600 && safe.Remaining == 600 && editor.Data.VaultSessionSeconds == 600 &&
            store.Load(out _).VaultSessionSeconds == 600, "The new time applies at once and is saved");
        safe.SetSession(120);
        timed.Close();
        Pump(1200);
        long left = safe.Remaining;
        opened.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Check(left < safe.SessionSeconds && safe.Remaining == safe.SessionSeconds, "A click in the vault window restarts the session timer");
        Click((Button)((DockPanel)opened.Entries.Children[0]).Children[0]);
        Check(opened.AddView.IsVisible && opened.Value.Password.Length == 0, "Editing does not load the saved password");
        Click(opened.RevealButton);
        Check(opened.Plain.Text == "example-text" && !opened.Value.IsVisible, "Show the saved password on request");
        Click(opened.RevealButton);
        Check(opened.Plain.Text.Length == 0 && opened.Value.Password.Length == 0, "Hide it again without marking it as changed");
        Click(opened.RevealButton);
        opened.Plain.Text = "changed-text";
        Click(opened.SaveButton);
        string stored = "";
        safe.Use(safe.List().Single().Id, value => stored = Encoding.Unicode.GetString(value));
        Check(stored == "changed-text" && opened.Plain.Text.Length == 0, "Save an edit made in the visible field");
        Click(opened.SecurityButton);
        Click(opened.ChangeCodeButton);
        opened.Current.Password = "demo value for disposable vault";
        opened.Next.Password = opened.NextAgain.Password = "123456789012";
        Click(opened.CodeButton);
        Check(opened.CodeView.IsVisible && opened.Warning.IsVisible, "A weak new code is explained in the window");
        opened.Next.Password = opened.NextAgain.Password = "second demo value for vault";
        opened.Dispatcher.InvokeAsync(() => Click(opened.CodeButton));
        for (int i = 0; i < 80 && !opened.ListView.IsVisible; i++) Pump(25);
        Check(opened.ListView.IsVisible && opened.Current.Password.Length == 0 && opened.Next.Password.Length == 0 && safe.List().Count == 1,
            "Change the code from the window and clear the fields");
        Guid? copiedId = null;
        var copying = new VaultWindow(safe, 60, false) { CopySecret = (_, _, id) => { copiedId = id; return System.Threading.Tasks.Task.FromResult(true); } };
        copying.Show();
        Pump(40);
        Click((Button)((DockPanel)copying.Entries.Children[0]).Children[1]);
        Pump(40);
        Check(copying.Copied && !copying.IsVisible && copiedId == safe.List().Single().Id, "Copy a password and close the vault window");
        Click(opened.NewButton);
        opened.NameField.Text = "New draft";
        opened.Value.Password = "disposable example";
        Click(opened.ClockButton);
        Check(safe.Unlocked && opened.AddView.IsVisible && opened.NameField.Text == "New draft", "The time does not lock the vault or discard a draft");
        Click(opened.LockButton);
        Pump(60);
        Check(opened.Warning.IsVisible, "Explain why the login form appeared");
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
