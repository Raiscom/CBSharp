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
    internal Action<string>? Notify { get; set; }
    internal Func<MenuLayout, bool>? SwitchLayout { get; set; }
    internal Func<PasteTarget, IntPtr, Clip, bool, Library, Task<string?>> Insert { get; init; } = Insertion.Run;
    private readonly Func<Library> load;
    private PasteTarget destination;
    private Action<Clip>? previewSelection;
    private bool busy, hiding, locked;
    private Point? lastPointer;
    private int pressed = None, pending = None;
    private MouseButton? button;
    private readonly DispatcherTimer hover = new(DispatcherPriority.Input);
    private System.Drawing.Point anchor;

    internal WheelWindow(Func<Library> load)
    {
        this.load = load;
        Title = "CB# — Быстрый буфер";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = null;
        FocusVisualStyle = null;
        Topmost = true;
        ShowInTaskbar = false;
        Width = Height = Wheel.Size;
        Content = new Viewbox { Child = Dial, Stretch = Stretch.Uniform, FocusVisualStyle = null };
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
            BeginPress(Dial.Hit(e.GetPosition(Dial)), e.ChangedButton);
            if (pressed != None) Dial.CaptureMouse();
            e.Handled = true;
        };
        Dial.LostMouseCapture += (_, _) => CancelPress();
        Dial.MouseUp += async (_, e) =>
        {
            e.Handled = true;
            await EndPress(Dial.Hit(e.GetPosition(Dial)), e.ChangedButton);
        };
        PreviewMouseWheel += (_, e) =>
        {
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
            if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || Dial.Query.Length >= 90) return;
            CancelHover();
            locked = false;
            Dial.Reset(load(), Dial.Query + e.Text);
            e.Handled = true;
        };
        Deactivated += (_, _) => { if (!hiding && IsVisible) Dismiss(false); };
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

    internal async Task EndPress(int slot, MouseButton key)
    {
        int down = pressed;
        bool sameButton = key == button;
        CancelPress();
        if (!sameButton || down == None || slot == None) return;
        bool draggedToEntry = key == MouseButton.Left && Dial.Model.Folder(down)
            && slot >= 10 && BranchOf(slot) == down && Dial.Item(slot) != null;
        if (slot == down || draggedToEntry) await Choose(slot, key == MouseButton.Right);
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

    internal void Prepare()
    {
        if (IsVisible || busy) return;
        Dial.Reset(load());
        var size = new Size(Dial.Width, Dial.Height);
        Dial.Measure(size);
        Dial.Arrange(new Rect(size));
    }

    internal void Open(PasteTarget target = default, Action<Clip>? preview = null)
    {
        if (busy) return;
        if (IsVisible) { Activate(); return; }
        destination = target;
        locked = false;
        previewSelection = preview;
        lastPointer = null;
        pressed = None;
        anchor = Forms.Cursor.Position;
        Title = Ui.T("CB# — Быстрый буфер", "CB# — Quick paste");
        Dial.Reset(load());
        _ = new WindowInteropHelper(this).EnsureHandle();
        Locate();
        Dial.Reveal();
        Show();
        if (!IsActive) Activate();
        Dial.Focus();
        lastPointer = Mouse.GetPosition(Dial);
    }

    private void Locate()
    {
        var bounds = Forms.Screen.FromPoint(anchor).WorkingArea;
        double scale = GetDpiForMonitor(MonitorFromPoint(anchor, 2), 0, out var raw, out _) == 0 ? raw / 96d : 1;
        double ratio = Math.Min(1, Math.Min(bounds.Width / (Dial.Width * scale), bounds.Height / (Dial.Height * scale)));
        int w = Math.Min(bounds.Width, (int)Math.Round(Dial.Width * scale * ratio));
        int h = Math.Min(bounds.Height, (int)Math.Round(Dial.Height * scale * ratio));
        int x = Math.Clamp(anchor.X - w / 2, bounds.Left, bounds.Right - w);
        int y = Math.Clamp(anchor.Y - h / 2, bounds.Top, bounds.Bottom - h);
        Width = w / scale;
        Height = h / scale;
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, w, h, 0x0014);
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

    internal async Task Choose(int slot, bool copyOnly = false)
    {
        CancelHover();
        if (busy || !IsVisible || slot == None) return;
        if (slot == Layout) { CycleLayout(); return; }
        if (slot == Back) { locked = false; Dial.Collapse(); return; }
        if (slot is Previous or Next)
        {
            Dial.Turn(slot == Previous ? -1 : 1);
            if (!Dial.Model.Inside) locked = false;
            return;
        }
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
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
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
        else if (key == Key.F3 && !e.IsRepeat) CycleLayout();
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

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
