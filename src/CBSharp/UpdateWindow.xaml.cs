using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace CBSharp;

// Offers a new version. Downloading and installing are two separate decisions of the user.
internal partial class UpdateWindow : Window
{
    private readonly UpdateState state;
    private readonly Release release;
    private readonly bool manual; // The release page has to be used instead.
    internal event Action? Accepted;
    internal event Action<Version>? Postponed;

    internal UpdateWindow(UpdateState state, bool canInstall)
    {
        this.state = state;
        release = state.Release ?? throw new InvalidOperationException();
        manual = release.Package == null || !canInstall;
        InitializeComponent();
        OldVersion.Text = Updater.Current.ToString();
        NewVersion.Text = release.Version.ToString();
        PageText.Text = release.Page.Host + release.Page.AbsolutePath;
        PageButton.ToolTip = Ui.T("Открыть этот выпуск на GitHub", "Open this release on GitHub");
        foreach (string line in release.Notes) NewsLines.Children.Add(HelpWindow.Bullet(line, 13));
        News.Visibility = release.Notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // The corner next to the clock does not cover the text the user is working on.
        SizeChanged += (_, _) =>
        {
            Left = SystemParameters.WorkArea.Right - ActualWidth - 16;
            Top = SystemParameters.WorkArea.Bottom - ActualHeight - 16;
        };
        state.Changed += Refresh;
        Closed += (_, _) => state.Changed -= Refresh;
        Refresh();
    }

    private void Refresh()
    {
        var step = state.Status;
        bool loading = step == UpdateState.Step.Downloading, ready = step == UpdateState.Step.Ready, failed = step == UpdateState.Step.Failed;
        long size = Math.Max(1, (release.Size + 524_288) / 1_048_576);
        Heading.Text = ready ? Ui.T("Обновление загружено", "Update downloaded") : Ui.T("Доступно новое обновление", "A new update is available");
        Question.Text = loading ? Ui.T($"Загружаю… {state.Percent}%", $"Downloading… {state.Percent}%")
            : ready ? Ui.T("Установить? CB# перезапустится. Записи и пароли сохранятся.", "Install it? CB# restarts. Your entries and passwords are kept.")
            : failed ? Ui.T("Не удалось загрузить. Проверьте подключение к интернету и повторите.", "Could not download the update. Check your internet connection and try again.")
            : manual ? Ui.T("Загрузить? Откроется страница этого выпуска на GitHub.", "Download it? The release page on GitHub opens.")
            : Ui.T($"Загрузить? Размер {size} МБ. Установка начнётся только после вашего согласия.", $"Download it? The size is {size} MB. It is installed only after you agree.");
        ActionButton.Content = ready ? Ui.T("Установить", "Install") : failed ? Ui.T("Повторить", "Try again") : Ui.T("Загрузить", "Download");
        ActionButton.Visibility = loading ? Visibility.Collapsed : Visibility.Visible;
        LaterButton.Content = loading ? Ui.T("Скрыть", "Hide") : Ui.T("Позже", "Later");
        Track.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        Bar.Width = (Width - 44) * state.Percent / 100;
    }

    internal void Say(string message) => Question.Text = message;

    private void ActionClick(object sender, RoutedEventArgs e)
    {
        if (!manual) { Accepted?.Invoke(); return; }
        if (OpenPage()) Close();
    }

    private void LaterClick(object sender, RoutedEventArgs e)
    {
        // Hiding a running download is not a refusal.
        if (!state.Busy) Postponed?.Invoke(release.Version);
        Close();
    }

    private void PageClick(object sender, RoutedEventArgs e) => OpenPage();

    private bool OpenPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(release.Page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (Updater.IsError(ex))
        {
            Say(Ui.T("Не удалось открыть браузер. Адрес страницы указан ниже.", "Could not open the browser. The page address is below."));
            return false;
        }
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        LaterClick(sender, e);
    }

    // Do not appear over a full-screen film, game or presentation.
    internal static bool MayInterrupt => SHQueryUserNotificationState(out int state) != 0 || state is 5 or 7;

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
