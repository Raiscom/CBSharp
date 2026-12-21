using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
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
    private VaultStore? vault;
    private VaultWindow? safe;
    private readonly DispatcherTimer vaultTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer handover = new() { Interval = TimeSpan.FromSeconds(2) };

    // Retry only the user's chosen shortcut while an older CB# is running.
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

        vault = new VaultStore(folder);
        vault.SetSession(library.VaultSessionSeconds);
        vaultTimer.Tick += VaultTick;
        vaultTimer.Start();
        SystemEvents.SessionSwitch += SessionSwitch;
        SystemEvents.PowerModeChanged += PowerChanged;
        panel = new MainWindow(library, store);
        panel.ShowSafe = () => OpenSafe(null, null, false);
        panel.SessionChanged = vault.SetSession;
        MainWindow = panel;
        wheel = new WheelWindow(() => panel.Data)
        {
            Manage = add => { if (add) panel.OpenNew(); else panel.Open(); },
            SwitchLayout = panel.ChangeLayout,
            SaveSelection = panel.SaveSelection,
            SafeRequested = OpenSafe
        };
        wheel.Dial.ToolsEnabled = true;
        panel.ShowPreview = () => wheel.Open(preview: panel.PreviewEntry);
        var handle = new WindowInteropHelper(wheel).EnsureHandle();
        Dispatcher.InvokeAsync(wheel.Prepare, DispatcherPriority.ApplicationIdle);
        hotkey = new Hotkey(handle, async () =>
        {
            if (panel.CanSummon) await wheel.InvokeAsync(hotkey?.Active ?? panel.Data.Shortcut);
        });
        if (!hotkey.TryChange(library.Shortcut, () => true) && AnotherCopy())
        {
            handover.Tick += HandoverTick;
            handover.Start();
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
            wheel.Notify(Ui.T($"Нажмите {hotkey.Active} для вставки. Чтобы сохранить текст, сначала выделите его.",
                $"Press {hotkey.Active} to insert. Select text first to save it."));
        }
    }

    private void VaultTick(object? sender, EventArgs e)
    {
        try { vault?.Tick(); }
        catch (Exception ex) when (VaultStore.IsError(ex))
        {
            wheel?.Notify?.Invoke(Ui.T("Не удалось обновить сейф. Доступ заблокирован.", "Vault update failed. Access locked."));
        }
    }

    private void SessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
            or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff) SecureDesktop();
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) SecureDesktop();
    }

    private void SecureDesktop() => Dispatcher.InvokeAsync(() =>
    {
        vault?.Lock();
        safe?.Close();
        wheel?.Dismiss(false);
    }, DispatcherPriority.Send);

    private async void OpenSafe(PasswordTarget? field, string? selectedText, bool copied)
    {
        if (safe != null || panel == null || vault == null) return;
        try
        {
            vault.Tick();
            safe = new VaultWindow(vault, panel.Data.SecretLifetimeSeconds, field != null, selectedText, copied);
            panel.ShowOwnedDialog(safe);
            if (safe.Selected is Guid id && field != null && !await field.InsertAsync(vault, id))
                wheel?.Notify?.Invoke(Ui.T("Пароль не введён. Проверьте исходное поле и фокус.", "Not filled. Check the original password field and focus."));
        }
        catch (Exception ex) when (VaultStore.IsError(ex))
        {
            vault.Lock();
            wheel?.Notify?.Invoke(Ui.T("Сейф заблокирован. Проверьте срок записи и доступ к файлу.", "Vault locked. Check expiry and file access."));
        }
        finally { safe = null; }
    }

    private void HandoverTick(object? sender, EventArgs e)
    {
        if (panel == null || hotkey == null || hotkey.Active != null)
        {
            handover.Stop();
            return;
        }
        bool ok = hotkey.TryChange(panel.Data.Shortcut, () => true);
        if (!ok && AnotherCopy()) return;
        handover.Stop();
        RefreshTray();
        if (ok) panel.Report(Ui.T($"Круг открывается по {hotkey.Active}.", $"Use {hotkey.Active} to open the wheel."));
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
        vaultTimer.Stop();
        SystemEvents.SessionSwitch -= SessionSwitch;
        SystemEvents.PowerModeChanged -= PowerChanged;
        vault?.Dispose();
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
