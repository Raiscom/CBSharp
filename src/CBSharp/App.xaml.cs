using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace CBSharp;

public partial class App : Application
{
    private Forms.NotifyIcon? tray;
    private TrayPanel? trayMenu;
    private static readonly string Version = typeof(App).Assembly.GetName().Version!.ToString(3);
    private Hotkey? hotkey;
    private EventWaitHandle? wake;
    private RegisteredWaitHandle? listener;
    private MainWindow? panel;
    private WheelWindow? wheel;
    private readonly DispatcherTimer handover = new() { Interval = TimeSpan.FromSeconds(2) };
    private Shortcut? temporary;

    // The fallback is session-only and limited to a concurrent CB# copy.
    private static bool AnotherCopy()
    {
        using var self = Process.GetCurrentProcess();
        bool found = false;
        foreach (var other in Process.GetProcessesByName(self.ProcessName))
        {
            using (other)
            {
                try { found |= other.Id != self.Id && other.SessionId == self.SessionId && !other.HasExited; }
                catch (InvalidOperationException) { }
            }
        }
        return found;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string folder = Path.Combine(AppContext.BaseDirectory, "Data");
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())));
        wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CBSharp." + key, out bool first);
        if (!first)
        {
            wake.Set();
            Shutdown();
            return;
        }

        var store = new LibraryStore(folder);
        Library library;
        string? warning;
        bool english = Array.Exists(e.Args, a => a == "--default-en") ||
            (!Array.Exists(e.Args, a => a == "--default-ru") && System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en");
        try { library = store.Load(out warning, english ? UiLanguage.English : UiLanguage.Russian); }
        catch (Exception ex) when (LibraryStore.IsFileError(ex))
        {
            MessageBox.Show(english ? $"Could not open the CB# library.\n{folder}\n\nCheck the folder permissions, library.json and library.json.bak. Extract the ZIP before starting CB#."
                : $"Не удалось открыть библиотеку CB#.\n{folder}\n\nПроверьте доступ к папке и файлы library.json и library.json.bak. Если вы открыли архив, сначала распакуйте его.",
                english ? "CB#  ·  Library unavailable" : "CB#  ·  Библиотека недоступна", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
            return;
        }

        panel = new MainWindow(library, store);
        MainWindow = panel;
        wheel = new WheelWindow(() => panel.Data)
        {
            Manage = add => { if (add) panel.OpenNew(); else panel.Open(); },
            SwitchLayout = panel.ChangeLayout
        };
        panel.ShowPreview = () => wheel.Open(preview: panel.PreviewEntry);
        var handle = new WindowInteropHelper(wheel).EnsureHandle();
        Dispatcher.InvokeAsync(wheel.Prepare, DispatcherPriority.ApplicationIdle);
        hotkey = new Hotkey(handle, () => { if (panel.CanSummon) wheel.Toggle(); });
        if (!hotkey.TryChange(library.Shortcut, () => true) && library.Shortcut == Shortcut.Default && AnotherCopy())
        {
            foreach (Key keyCode in new[] { Key.B, Key.Space })
            {
                var alternate = Shortcut.Default with { Key = keyCode };
                if (!hotkey.TryChange(alternate, () => true)) continue;
                temporary = alternate;
                handover.Tick += HandoverTick;
                handover.Start();
                break;
            }
        }

        using var iconStream = GetResourceStream(new Uri("/CBSharp;component/Assets/CBSharp.ico", UriKind.Relative)).Stream;
        using var loadedIcon = new System.Drawing.Icon(iconStream, Forms.SystemInformation.SmallIconSize);
        tray = new Forms.NotifyIcon
        {
            Icon = (System.Drawing.Icon)loadedIcon.Clone(),
            Visible = true
        };
        tray.MouseUp += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Right)
            {
                if (wheel.IsVisible) wheel.Dismiss(false);
                (trayMenu ??= new TrayPanel(panel)).ShowNearPointer();
            }
            else if (args.Button == Forms.MouseButtons.Left) panel.Open();
        };
        panel.Hotkey = hotkey;
        panel.HotkeyChanged = RefreshTray;
        wheel.Notify = text => tray.ShowBalloonTip(2300, "CB#", text, Forms.ToolTipIcon.Info);
        RefreshTray();
        // Launching a shortcut from Explorer has no insertion target. Only
        // the global hotkey can open the wheel for live insertion.
        listener = ThreadPool.RegisterWaitForSingleObject(wake, (_, _) =>
            Dispatcher.InvokeAsync(panel.Open), null, Timeout.Infinite, false);
        if (warning != null || hotkey.Active == null)
        {
            panel.OpenPreferences();
            panel.Report(warning ?? Ui.T("Сочетание занято. Выберите другую горячую клавишу.", "Shortcut in use. Choose another keyboard shortcut."));
        }
        else
        {
            wheel.Notify(handover.IsEnabled
                ? Ui.T($"CB# {Version} готов. В поле ввода нажмите {hotkey.Active}. Когда освободится Ctrl + Alt + V, круг снова откроется по нему.",
                    $"Use {hotkey.Active} in a text field until Ctrl + Alt + V is available again.")
                : Ui.T($"В поле ввода нажмите {hotkey.Active}. Наведите на папку и щёлкните по записи для вставки.",
                    $"Press {hotkey.Active} in a text field. Hover over a folder and click an entry to insert it."));
        }
    }

    private void HandoverTick(object? sender, EventArgs e)
    {
        if (panel == null || hotkey == null || hotkey.Active != temporary || panel.Data.Shortcut != Shortcut.Default)
        {
            handover.Stop();
            return;
        }
        bool ok = hotkey.TryChange(panel.Data.Shortcut, () => true);
        if (!ok && AnotherCopy()) return;
        handover.Stop();
        RefreshTray();
        wheel?.Notify?.Invoke(ok ? Ui.T("Круг CB# снова открывается по Ctrl + Alt + V.", "The wheel is back on Ctrl + Alt + V.")
            : Ui.T($"Ctrl + Alt + V занято другой программой. Работает {hotkey.Active}. Выберите сочетание в настройках.",
                $"Ctrl + Alt + V is busy. Use {hotkey.Active} or change the shortcut in Settings."));
    }

    private void RefreshTray()
    {
        if (tray == null) return;
        panel!.RefreshShortcut();
        tray.Text = hotkey?.Active is Shortcut key ? $"CB# {Version}  ·  {key}  ·  {MenuModel.LayoutName(panel.Data.Layout)}" : Ui.T("CB#  ·  Выберите горячую клавишу", "CB#  ·  Choose a shortcut");
        trayMenu?.Refresh();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        handover.Stop();
        listener?.Unregister(null);
        wake?.Dispose();
        hotkey?.Dispose();
        if (tray != null)
        {
            tray.Visible = false;
            tray.Icon?.Dispose();
            tray.Dispose();
        }
        base.OnExit(e);
    }
}
