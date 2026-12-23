using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace CBSharp;

internal partial class TrayPanel : Window
{
    private readonly MainWindow editor;
    internal OutsideWatch Outside { get; }
    private const double UpdateHeight = 38;
    private readonly double height;

    internal TrayPanel(MainWindow editor)
    {
        this.editor = editor;
        InitializeComponent();
        height = Height;
        VersionText.Text = typeof(App).Assembly.GetName().Version!.ToString(3);
        Outside = new OutsideWatch(this, Hide);
        Deactivated += (_, _) => { if (IsVisible) Hide(); };
        Refresh();
    }

    internal void Refresh()
    {
        bool offered = editor.Updates?.Offered == true;
        UpdateItem.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        UpdateItem.IsEnabled = editor.Updates?.Busy != true;
        UpdateText.Text = offered ? editor.Updates!.Label : "";
        Height = height + (offered ? UpdateHeight : 0);
        ShortcutText.Text = editor.Hotkey?.Active?.ToString() ?? (editor.Hotkey == null ?
            editor.Data.Shortcut.ToString() : Ui.T("Не задана", "Unassigned"));
        Folders.Tag = editor.Data.Layout == MenuLayout.Folders ? "selected" : null;
        Entries.Tag = editor.Data.Layout == MenuLayout.Direct ? "selected" : null;
        Map.Tag = editor.Data.Layout == MenuLayout.Map ? "selected" : null;
        MainWindow.DrawChips(Chips, ColorSet.Get(editor.Data.Palette, editor.Data.Custom));
    }

    internal void ShowNearPointer()
    {
        Refresh();
        var cursor = Forms.Cursor.Position;
        var area = Forms.Screen.FromPoint(cursor).WorkingArea;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        double scale = GetDpiForMonitor(MonitorFromPoint(cursor, 2), 0, out uint raw, out _) == 0 ? raw / 96d : 1;
        int w = (int)Math.Round(Width * scale), h = (int)Math.Round(Height * scale);
        int gap = (int)Math.Round(8 * scale);
        int left = Math.Clamp(cursor.X - w + gap, area.Left + gap, Math.Max(area.Left + gap, area.Right - w - gap));
        int preferred = cursor.Y - h - gap < area.Top ? cursor.Y + gap : cursor.Y - h - gap;
        int top = Math.Clamp(preferred, area.Top + gap, Math.Max(area.Top + gap, area.Bottom - h - gap));
        SetWindowPos(handle, IntPtr.Zero, left, top, w, h, 0x0014);
        Show();
        Activation.Take(this);
        OpenButton.Focus();
    }

    private void SelectMode(object sender, RoutedEventArgs e)
    {
        if (!editor.ChangeLayout(sender == Map ? MenuLayout.Map : sender == Entries ? MenuLayout.Direct : MenuLayout.Folders))
        {
            Hide();
            editor.Open();
        }
        else Refresh();
    }

    private void OpenEditor(object sender, RoutedEventArgs e) { Hide(); editor.Open(); }
    private void AddEntry(object sender, RoutedEventArgs e) { Hide(); editor.OpenNew(); }
    private void OpenSettings(object sender, RoutedEventArgs e) { Hide(); editor.OpenPreferences(); }
    private void OpenSafe(object sender, RoutedEventArgs e) { Hide(); editor.ShowSafe?.Invoke(); }
    private void OpenAppearance(object sender, RoutedEventArgs e) { Hide(); editor.Open(); editor.ShowAppearance(); }
    private void OpenHelp(object sender, RoutedEventArgs e) { Hide(); editor.HelpRequested?.Invoke(); }
    private void RunUpdate(object sender, RoutedEventArgs e) { Hide(); editor.UpdateRequested?.Invoke(); }
    private void Quit(object sender, RoutedEventArgs e) { Hide(); editor.RequestExit(); }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || (e.SystemKey == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt)) Hide();
        else if (e.Key == Key.F1) OpenHelp(sender, e);
        else if (e.Key == Key.F2) OpenEditor(sender, e);
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) AddEntry(sender, e);
        else if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
            (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(e.Key is Key.Up or Key.Left ?
                FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
        else return;
        e.Handled = true;
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
