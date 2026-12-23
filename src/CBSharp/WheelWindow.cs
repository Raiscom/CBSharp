using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using static CBSharp.MenuModel;

namespace CBSharp;

internal sealed class WheelWindow : Window
{
    internal Wheel Dial { get; } = new();
    internal Action<bool>? Manage { get; set; }
    internal Action? HelpRequested { get; set; }
    internal Action<string>? Notify { get; set; }
    internal Func<MenuLayout, bool>? SwitchLayout { get; set; }
    internal Func<Clip, string?>? SaveSelection { get; set; }
    internal Func<Clip, string?>? UpdateEntry { get; set; }
    internal Action<PasswordTarget?, string?, bool>? SafeRequested { get; set; }
    private readonly StackPanel surface = new() { Orientation = Orientation.Horizontal, FocusVisualStyle = null };
    // Room for a panel is part of the window from the start. Moving a transparent window later
    // would show the wheel in the wrong place for a moment.
    private const double PanelWidth = 376;
    private readonly Border side = new() { Width = PanelWidth, FocusVisualStyle = null };
    private bool lending; // The other program has the focus while it copies its selection.
    internal QuickSave? Quick { get; private set; }
    internal QuickEdit? Edit { get; private set; }
    private string? replacement; // Selected text that waits for an entry to update.
    private (Guid Id, string Title, string Body)? draft;
    private bool shortcutHeld; // Ctrl is still down from the shortcut that opened the wheel.
    private bool editPress; // Ctrl was down when the button was pressed.
    private SelectionReader.Result selection;
    internal Func<PasteTarget, Shortcut, IntPtr, int, Task<SelectionReader.Result>> Copy { get; init; } = SelectionReader.CopyAsync;
    internal Func<PasteTarget, Task<bool?>> Notice { get; init; } = SelectionReader.NoticeAsync;
    private bool noticed; // The other program reported selected text after the wheel had opened.
    private int opening;
    private bool probing;
    private bool leading;
    internal Func<PasteTarget, IntPtr, Clip, bool, Library, Task<string?>> Insert { get; init; } = Insertion.Run;
    private readonly Func<Library> load;
    private PasteTarget destination;
    private Action<Clip>? previewSelection;
    private bool busy, hiding, locked;
    private Point? lastPointer;
    private int pressed = None, pending = None;
    private MouseButton? button;
    internal OutsideWatch Outside { get; }
    private readonly DispatcherTimer hover = new(DispatcherPriority.Input);
    private System.Drawing.Point anchor;

    internal WheelWindow(Func<Library> load)
    {
        this.load = load;
        Title = "Clipboard# — Быстрый буфер";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        FocusVisualStyle = null;
        Topmost = true;
        ShowInTaskbar = false;
        Width = Height = Wheel.Size;
        surface.Children.Add(Dial);
        surface.Children.Add(side);
        Content = new Viewbox { Child = surface, Stretch = Stretch.Uniform, FocusVisualStyle = null };
        hover.Tick += (_, _) =>
        {
            hover.Stop();
            if (Dial.Hot == pending && Dial.Model.Folder(pending))
                Dial.Expand(pending, true);
            pending = None;
        };
        Dial.MouseMove += (_, e) => PointAt(e.GetPosition(Dial));
        Dial.MouseLeave += (_, e) =>
        {
            FinishOutwardHover(e.GetPosition(Dial));
            CancelHover();
            lastPointer = null;
            Dial.Select(None);
        };
        Dial.MouseDown += (_, e) =>
        {
            if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            editPress = ControlHeld;
            BeginPress(Dial.Hit(e.GetPosition(Dial)), e.ChangedButton);
            if (pressed != None) Dial.CaptureMouse();
            e.Handled = true;
        };
        Dial.LostMouseCapture += (_, _) => CancelPress();
        Dial.MouseUp += async (_, e) =>
        {
            e.Handled = true;
            await EndPress(Dial.Hit(e.GetPosition(Dial)), e.ChangedButton, editPress || ControlHeld);
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (Quick?.IsMouseOver == true || Edit?.IsMouseOver == true) return;
            CancelPress();
            CancelHover();
            int slot = Dial.Hit(e.GetPosition(Dial));
            int branch = BranchOf(slot);
            if (Dial.Model.Folder(branch) && branch != Dial.Active && (Dial.IsMap || Dial.Model.ChildPages(branch) > 1))
                Dial.Expand(branch);
            Dial.Turn(-Math.Sign(e.Delta), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            if (!Dial.Model.Inside) locked = false;
            e.Handled = true;
        };
        PreviewKeyDown += OnKey;
        PreviewTextInput += (_, e) =>
        {
            if (Quick?.IsKeyboardFocusWithin == true || Edit?.IsKeyboardFocusWithin == true) return;
            if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || Dial.Query.Length >= 90) return;
            CancelHover();
            locked = false;
            Dial.Reset(load(), Dial.Query + e.Text);
            e.Handled = true;
        };
        Outside = new OutsideWatch(this, () => Dismiss(false));
        Deactivated += (_, _) => { if (!hiding && !lending && IsVisible) Dismiss(false); };
    }

    // Read the key itself. Key events do not arrive while the wheel has no focus.
    private bool ControlHeld
    {
        get
        {
            bool down = (GetAsyncKeyState(0x11) & 0x8000) != 0;
            shortcutHeld &= down;
            return down && !shortcutHeld;
        }
    }

    internal void BeginPress(int slot, MouseButton key)
    {
        CancelHover();
        pressed = slot;
        button = key;
        if (slot == None && !Dial.IsMap) Dismiss();
        else if (key == MouseButton.Left && Dial.Model.Folder(slot))
            Dial.Expand(slot, true);
    }

    internal async Task EndPress(int slot, MouseButton key, bool edit = false)
    {
        int down = pressed;
        bool sameButton = key == button;
        CancelPress();
        if (!sameButton || down == None || slot == None) return;
        bool draggedToEntry = key == MouseButton.Left && Dial.Model.Folder(down)
            && slot >= 10 && BranchOf(slot) == down && Dial.Item(slot) != null;
        if (slot == down || draggedToEntry) await Choose(slot, key == MouseButton.Right, edit);
    }

    private void CancelPress()
    {
        button = null;
        pressed = None;
        if (Dial.IsMouseCaptured) Dial.ReleaseMouseCapture();
    }

    private void CancelHover()
    {
        hover.Stop();
        pending = None;
    }

    // A quick radial gesture may reach the edge before the dwell timer fires.
    // Continue only if it crossed the rim of that same folder.
    private void FinishOutwardHover(Point p)
    {
        if (pending == None || locked || Dial.IsMap || Dial.Model.Inside || !Dial.Model.Folder(pending)) return;
        var center = new Point(Wheel.Center, Wheel.Center);
        var offset = p - center;
        if (offset.Length < Wheel.Outer || offset.Length > Wheel.LeafOut + 8) return;
        offset.Normalize();
        if (Dial.Hit(center + offset * (Wheel.Outer - 10)) != pending) return;
        int folder = pending;
        CancelHover();
        Dial.Expand(folder, true);
    }

    internal void PointAt(Point p)
    {
        _ = ControlHeld; // Notice when the shortcut is released.
        if (lastPointer != null && (lastPointer.Value - p).Length < .75) return;
        lastPointer = p;
        int slot = Dial.Hit(p);
        if (slot == None && pending != None)
        {
            FinishOutwardHover(p);
            slot = Dial.Hit(p);
        }
        if (slot == Dial.Hot) return;
        CancelHover();
        Dial.Select(slot);
        Dial.Cursor = slot == None ? Cursors.Arrow : Cursors.Hand;
        if (pressed != None) return;
        if (Dial.IsMap && slot >= 0)
        {
            Dial.Expand(BranchOf(slot));
            Dial.Select(slot);
        }
        else if (!locked && Dial.Model.Folder(slot) && Dial.Active != slot)
        {
            // Moving across an adjacent folder on the way to a command must not switch instantly.
            pending = slot;
            hover.Interval = TimeSpan.FromMilliseconds(Dial.Model.Inside ? 145 : 75);
            hover.Start();
        }
    }

    internal void Toggle()
    {
        if (busy) return;
        if (IsVisible) Dismiss();
        else Open(PasteTarget.Capture());
    }

    internal async Task InvokeAsync(Shortcut key)
    {
        if (busy || probing) return;
        if (IsVisible) { Dismiss(); return; }
        var target = PasteTarget.Capture();
        if (target.Window == IntPtr.Zero) { Open(); return; }
        probing = true;
        try
        {
            var result = await SelectionReader.CaptureAsync(target, key);
            if (target == PasteTarget.Capture() && !IsVisible) Open(target, selected: result);
        }
        finally { probing = false; }
    }

    private async Task ReadExplicitly()
    {
        if (Quick != null) { Quick.Filter.Focus(); return; }
        if (selection.State == SelectionReader.Status.Ready && selection.Text != null && SaveSelection != null) { OpenQuick(); return; }
        if (!IsActive) return;
        var target = destination;
        var key = load().Shortcut;
        probing = true;
        try
        {
            if (!await KeysReleased()) return;
            bool final = selection.State is SelectionReader.Status.Password or SelectionReader.Status.TooLong;
            var result = final ? selection : await Borrow(target, key, 900);
            if (!IsVisible) return;
            if (result.State != SelectionReader.Status.Ready)
            {
                Dismiss();
                Notify?.Invoke(result.State switch
                {
                    SelectionReader.Status.Password => Ui.T("Содержимое поля пароля не читается.", "Password fields are never read."),
                    SelectionReader.Status.TooLong => Ui.T("Можно сохранить до 64 000 символов.", "Select up to 64,000 characters."),
                    _ => Ui.T("Выделите текст и снова вызовите круг.", "Select text and open the wheel again.")
                });
                return;
            }
            Select(result);
            OpenQuick();
        }
        finally { probing = false; }
    }

    // The wheel stays on the screen and only lends the focus, so nothing blinks.
    private async Task<SelectionReader.Result> Borrow(PasteTarget target, Shortcut key, int limit)
    {
        lending = true;
        try
        {
            target.Restore();
            var result = await Copy(target, key, new WindowInteropHelper(this).Handle, limit);
            if (!IsVisible) return result;
            // The user has moved to another program.
            if (result.State == SelectionReader.Status.Changed && PasteTarget.Capture() != target) { Dismiss(false); return result; }
            Activation.Take(this);
            Dial.Focus();
            return result;
        }
        finally { lending = false; }
    }

    private void Select(SelectionReader.Result selected)
    {
        selection = selected;
        Dial.Selected = selected.State == SelectionReader.Status.Ready && selected.Text != null && SaveSelection != null;
        RefreshHint();
    }

    private void RefreshHint() => Dial.Replacing = (Dial.Selected || noticed) && UpdateEntry != null && previewSelection == null && Quick == null && Edit == null;

    // Browsers and programs built on them describe their page only some time after the first question.
    // The answer decides about the hint alone. The text itself is still read when the user asks for it.
    private async Task NoticeSelection()
    {
        var target = destination;
        int id = ++opening;
        for (int i = 0; i < 10; i++)
        {
            await Task.Delay(i < 3 ? 120 : 300);
            if (id != opening || !IsVisible || Dial.Selected) return;
            // A page that is still being described may look as if nothing were selected.
            if (await Notice(target) is not bool found || (!found && i < 5)) continue;
            if (id != opening || !IsVisible) return;
            noticed = found;
            RefreshHint();
            return;
        }
    }

    // The keys of the shortcut must be up, or the other program would receive them.
    private async Task<bool> KeysReleased()
    {
        while (IsVisible && (Keyboard.Modifiers != ModifierKeys.None || Keyboard.IsKeyDown(Key.S))) await Task.Delay(15);
        return IsVisible;
    }

    // A program that does not expose its selection is asked for a copy before the entry opens.
    private async Task EditAsync(Clip item)
    {
        if (replacement != null || Quick != null || Edit != null || destination.Window == IntPtr.Zero ||
            selection.State is SelectionReader.Status.Ready or SelectionReader.Status.Password or SelectionReader.Status.TooLong)
        {
            OpenEdit(item);
            return;
        }
        var target = destination;
        probing = true;
        try
        {
            // An empty answer is usually true, so do not keep the user waiting.
            var result = await Borrow(target, load().Shortcut, selection.State == SelectionReader.Status.Empty ? 300 : 700);
            if (!IsVisible) return;
            bool usable = result.State == SelectionReader.Status.Ready && !result.Line;
            Select(usable ? result : new(SelectionReader.Status.Empty));
            OpenEdit(item);
        }
        finally { probing = false; }
    }

    private void RemoveQuick()
    {
        if (Quick != null)
        {
            Quick.Finished -= FinishQuick;
            side.Child = null;
            Quick = null;
            RefreshHint();
        }
    }

    private void Place(bool before)
    {
        if (leading == before) return;
        leading = before;
        surface.Children.Remove(side);
        surface.Children.Insert(before ? 0 : 1, side);
    }

    // Selecting text is common, saving it is not. The panel opens only on request.
    private void OpenQuick()
    {
        if (!IsVisible) return;
        RemoveEdit(true);
        StopReplacing();
        AttachQuick(selection, leading);
        Locate();
        if (Quick == null) return;
        Quick.UpdateLayout();
        Quick.Filter.Focus();
    }

    internal void AttachQuick(SelectionReader.Result selected, bool before)
    {
        RemoveQuick();
        selection = selected;
        if (selected.State != SelectionReader.Status.Ready || selected.Text == null || SaveSelection == null) return;
        Place(before);
        Quick = new QuickSave(load(), selected.Text, SaveSelection) { VerticalAlignment = VerticalAlignment.Center };
        side.Child = Quick;
        Quick.Finished += FinishQuick;
        RefreshHint();
    }

    internal void OpenEdit(Clip item)
    {
        if (UpdateEntry == null || previewSelection != null) return;
        if (selection.State == SelectionReader.Status.Ready) replacement ??= selection.Text;
        RemoveQuick();
        RemoveEdit(true);
        bool restored = replacement == null && draft?.Id == item.Id;
        string? note = replacement != null ? QuickEdit.FilledNote
            : restored ? Ui.T("Возвращён текст, который вы не успели сохранить.", "Restored the text you had not saved.") : null;
        Edit = new QuickEdit(item, UpdateEntry, restored ? draft!.Value.Title : null, restored ? draft!.Value.Body : replacement, note, replacement != null)
        {
            VerticalAlignment = VerticalAlignment.Center
        };
        Edit.Finished += FinishEdit;
        side.Child = Edit;
        RefreshHint();
        Dial.Reveal(item.Id);
        Locate();
        Edit.UpdateLayout();
        Edit.Begin();
    }

    private void RemoveEdit(bool keepDraft)
    {
        if (Edit == null) return;
        if (!keepDraft && draft?.Id == Edit.Item.Id) draft = null;
        else if (keepDraft && !Edit.Filled && Edit.Changed) draft = (Edit.Item.Id, Edit.TitleField.Text, Edit.BodyField.Text);
        Edit.Finished -= FinishEdit;
        side.Child = null;
        Edit = null;
        RefreshHint();
    }

    private void FinishEdit(QuickEdit.Choice choice)
    {
        var id = Edit!.Item.Id;
        RemoveEdit(choice == QuickEdit.Choice.Close);
        StopReplacing();
        if (choice == QuickEdit.Choice.Saved)
        {
            // The new text may no longer match the search that found the entry.
            Dial.Reset(load());
            Dial.Reveal(id);
        }
        Locate();
        Dial.Focus();
        lastPointer = Mouse.GetPosition(Dial);
    }

    private void StopReplacing()
    {
        replacement = null;
        Dial.Prompt = null;
    }

    private void FinishQuick(QuickSave.Choice choice)
    {
        if (choice == QuickSave.Choice.Update)
        {
            replacement = selection.Text;
            RemoveQuick();
            Dial.Collapse();
            Dial.Prompt = Ui.T("Какую запись обновить?", "Which entry to update?");
            Locate();
            Dial.Focus();
            return;
        }
        if (choice == QuickSave.Choice.Cancel)
        {
            RemoveQuick();
            Locate();
            Dial.Focus();
            return;
        }
        var selected = selection;
        Dismiss();
        if (choice == QuickSave.Choice.Vault) SafeRequested?.Invoke(null, selected.Text, selected.Copied);
    }

    internal void Prepare()
    {
        if (IsVisible || busy) return;
        Dial.Reset(load());
        var size = new Size(Dial.Width, Dial.Height);
        Dial.Measure(size);
        Dial.Arrange(new Rect(size));
    }

    internal void Open(PasteTarget target = default, Action<Clip>? preview = null, SelectionReader.Result selected = default)
    {
        if (busy) return;
        if (IsVisible) { Activation.Take(this); return; }
        destination = target;
        locked = false;
        shortcutHeld = (GetAsyncKeyState(0x11) & 0x8000) != 0;
        previewSelection = preview;
        lastPointer = null;
        pressed = None;
        anchor = Forms.Cursor.Position;
        var area = Forms.Screen.FromPoint(anchor).WorkingArea;
        Place(anchor.X > area.Left + area.Width / 2);
        Select(selected);
        Title = Ui.T("Clipboard# — Быстрый буфер", "Clipboard# — Quick paste");
        Dial.Reset(load());
        _ = new WindowInteropHelper(this).EnsureHandle();
        Locate();
        Dial.Reveal();
        Show();
        Activation.Take(this);
        Dial.Focus();
        lastPointer = Mouse.GetPosition(Dial);
        if (target.Window != IntPtr.Zero && preview == null &&
            selected.State is SelectionReader.Status.Unsupported or SelectionReader.Status.Unavailable or SelectionReader.Status.Empty) _ = NoticeSelection();
    }

    private void Locate()
    {
        var bounds = Forms.Screen.FromPoint(anchor).WorkingArea;
        double scale = GetDpiForMonitor(MonitorFromPoint(anchor, 2), 0, out var raw, out _) == 0 ? raw / 96d : 1;
        double needed = Dial.Width + (side.Child == null ? 0 : PanelWidth);
        double ratio = Math.Min(1, Math.Min(bounds.Width / (needed * scale), bounds.Height / (Dial.Height * scale)));
        int w = (int)Math.Round((Dial.Width + PanelWidth) * scale * ratio);
        int h = Math.Min(bounds.Height, (int)Math.Round(Dial.Height * scale * ratio));
        // The empty side is transparent and may reach past the edge. The wheel and an open panel may not.
        int visible = Math.Min(bounds.Width, (int)Math.Round(needed * scale * ratio)), hidden = side.Child == null && leading ? w - visible : 0;
        int before = (int)Math.Round((Dial.Width / 2 + (leading ? PanelWidth : 0)) * scale * ratio);
        int x = Math.Clamp(anchor.X - before + hidden, bounds.Left, bounds.Right - visible) - hidden;
        int y = Math.Clamp(anchor.Y - h / 2, bounds.Top, bounds.Bottom - h);
        Width = w / scale;
        Height = h / scale;
        var handle = new WindowInteropHelper(this).Handle;
        // Leave the window alone if it is already there.
        if (GetWindowRect(handle, out var now) && now.Left == x && now.Top == y && now.Right - x == w && now.Bottom - y == h) return;
        SetWindowPos(handle, IntPtr.Zero, x, y, w, h, 0x0014);
    }

    internal void Dismiss(bool restore = true)
    {
        if (hiding || !IsVisible) return;
        hiding = true;
        try
        {
            CancelHover();
            CancelPress();
            Dial.StopMotion();
            var target = destination;
            destination = default;
            bool active = IsActive;
            Hide();
            RemoveQuick();
            RemoveEdit(true);
            StopReplacing();
            noticed = false;
            opening++;
            Select(default);
            if (restore && active) target.Restore();
        }
        finally { hiding = false; }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Dismiss();
        base.OnClosing(e);
    }

    internal void CycleLayout()
    {
        CancelHover();
        locked = false;
        if (SwitchLayout?.Invoke(NextLayout(Dial.Model.Mode)) != true) return;
        Dial.Reset(load(), Dial.Query);
        if (IsVisible)
        {
            Locate();
            Dial.Reveal();
            Dial.Focus();
            lastPointer = Mouse.GetPosition(Dial);
        }
    }

    internal async Task Choose(int slot, bool copyOnly = false, bool edit = false)
    {
        CancelHover();
        if (busy || probing || !IsVisible || slot == None) return;
        if (slot == CaptureSelection) { if (!copyOnly) await ReadExplicitly(); return; }
        if (slot == Safe)
        {
            if (copyOnly || !IsActive) return;
            var field = selection.Field;
            Dismiss();
            SafeRequested?.Invoke(field, null, false);
            return;
        }
        if (slot == Layout) { CycleLayout(); return; }
        if (slot == Back) { locked = false; Dial.Collapse(); return; }
        if (slot is Previous or Next)
        {
            Dial.Turn(slot == Previous ? -1 : 1);
            if (!Dial.Model.Inside) locked = false;
            return;
        }
        if (slot == MenuModel.Manage && replacement != null && Edit == null) { StopReplacing(); return; }
        if (slot is MenuModel.Manage or Add)
        {
            Dismiss(false);
            Manage?.Invoke(slot == Add);
            return;
        }
        if (Dial.Model.Folder(slot))
        {
            locked = !Dial.IsMap;
            Dial.Expand(slot, true);
            return;
        }
        if (Dial.Item(slot) is not Clip item) return;
        if (previewSelection != null)
        {
            Dismiss(false);
            previewSelection(item);
            return;
        }
        if (!copyOnly && UpdateEntry != null && (edit || replacement != null || Edit != null)) { await EditAsync(item); return; }
        var target = IsActive ? destination : default;
        busy = true;
        try
        {
            Dismiss();
            var warning = await Insert(target, new WindowInteropHelper(this).Handle, item, copyOnly, load());
            if (warning != null) Notify?.Invoke(warning);
        }
        finally { busy = false; }
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        if (Edit?.IsKeyboardFocusWithin == true || (Quick?.IsKeyboardFocusWithin == true && e.Key != Key.F3)) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        // A held modifier repeats and must not cancel the click made with it.
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt) return;
        e.Handled = true;
        CancelPress();
        CancelHover();
        if (key == Key.Escape)
        {
            locked = false;
            if (Dial.Query.Length > 0) Dial.Reset(load());
            else if (Dial.Model.Inside) Dial.Collapse();
            else Dismiss();
        }
        else if (key == Key.Back)
        {
            locked = false;
            var q = Dial.Query;
            if (q.Length == 0) Dial.Collapse();
            else Dial.Reset(load(), q[..^(q.Length > 1 && char.IsSurrogatePair(q, q.Length - 2) ? 2 : 1)]);
        }
        else if (key is Key.Left or Key.Up) Dial.Step(-1);
        else if (key is Key.Right or Key.Down) Dial.Step(1);
        else if (key is Key.PageDown or Key.PageUp or Key.Tab)
        {
            Dial.Turn(key == Key.PageUp || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1, key == Key.Tab);
            if (!Dial.Model.Inside) locked = false;
        }
        else if (key == Key.F1)
        {
            Dismiss(false);
            HelpRequested?.Invoke();
        }
        else if (key == Key.F3 && !e.IsRepeat) CycleLayout();
        else if (key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (!e.IsRepeat && !probing) await ReadExplicitly();
        }
        else if (key == Key.F4 && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (Dial.Item(Dial.Hot) is Clip chosen && !probing) await EditAsync(chosen);
        }
        else if (key == Key.F2 || (key == Key.N && Keyboard.Modifiers == ModifierKeys.Control))
        {
            Dismiss(false);
            Manage?.Invoke(key != Key.F2);
        }
        else if (key == Key.Enter && !e.IsRepeat && Dial.Used > 0)
            await Choose(Dial.Model.DefaultSlot);
        else
        {
            int digit = key switch
            {
                >= Key.D1 and <= Key.D6 => key - Key.D0,
                >= Key.NumPad1 and <= Key.NumPad6 => key - Key.NumPad0,
                _ => 0
            };
            if (digit > 0 && (Dial.Query.Length == 0 || Keyboard.Modifiers == ModifierKeys.Alt))
            {
                if (!e.IsRepeat) await Choose(Dial.Model.Number(digit - 1));
            }
            else e.Handled = false;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Bounds bounds);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
