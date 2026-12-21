using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CBSharp;

internal partial class VaultWindow : Window
{
    private readonly VaultStore store;
    private readonly long retention;
    private readonly bool canInsert;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool pin, pendingSelection, working, closed;
    private Guid? edit;
    internal Guid? Selected { get; private set; }

    internal VaultWindow(VaultStore store, long retention, bool canInsert, string? selectedText = null, bool copied = false)
    {
        this.store = store;
        this.retention = retention;
        this.canInsert = canInsert;
        InitializeComponent();
        pin = store.IsPin;
        if (selectedText != null)
        {
            pendingSelection = true;
            if (VaultStore.SafeLine(selectedText))
            {
                Value.Password = selectedText;
                InputHint.Text = copied
                    ? Ui.T("Текст был скопирован через Windows и может оставаться в буфере и его истории.", "Windows may still have the copied text in the clipboard or its history.")
                    : Ui.T("Пароль взят из выделения. Придумайте название.", "Password filled from the selection. Give it a name.");
            }
            else InputHint.Text = Ui.T("Для сейфа нужна одна строка до 512 знаков. Введите пароль вручную.", "Enter a single line of up to 512 characters.");
        }
        SourceInitialized += (_, _) => PopupPlacement.NearPointer(this);
        timer.Tick += (_, _) => UpdateClock();
        Loaded += (_, _) =>
        {
            store.Changed += StoreChanged;
            timer.Start();
            Activate();
            FocusFirst();
        };
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            store.Changed -= StoreChanged;
            if (working) store.Lock();
            ClearFields();
        };
        if (store.Faulted) FailClosed();
        else if (store.Unlocked) Ready();
        else Login();
    }

    private void FocusFirst()
    {
        if (LoginView.Visibility == Visibility.Visible) Master.Focus();
        else if (AddView.Visibility == Visibility.Visible) NameField.Focus();
        else if (Find.Visibility == Visibility.Visible) Find.Focus();
        else NewButton.Focus();
    }

    private void HeaderDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void ClearFields()
    {
        Master.Clear();
        Again.Clear();
        NameField.Clear();
        Value.Clear();
        Entries.Children.Clear();
        Find.Clear();
        edit = null;
        pendingSelection = false;
    }

    private void Warn(string message)
    {
        Warning.Text = message;
        Warning.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FailClosed()
    {
        SecurityView.Visibility = SecurityButton.Visibility = LoginView.Visibility = AddView.Visibility = ListView.Visibility = LockButton.Visibility = Visibility.Collapsed;
        ClearFields();
        Warn(Ui.T("Не удалось открыть сейф. Проверьте профиль Windows и доступ к Data. Исходный файл сохранён.",
            "Vault unavailable. Check your Windows profile and Data folder permissions. The original file was kept."));
    }

    private void StoreChanged()
    {
        if (store.Faulted) { FailClosed(); return; }
        if (!store.Unlocked)
        {
            // An entry can expire in the background while the login form
            // is open. Only clear a draft when transitioning out of a session.
            if (LoginView.Visibility == Visibility.Visible) return;
            ClearFields();
            Login();
            Master.Focus();
        }
        else if (ListView.Visibility == Visibility.Visible) Fill();
        else if (edit.HasValue && !store.Contains(edit.Value))
        {
            ShowList();
            Warn(Ui.T("Срок записи истёк.", "Entry expired."));
        }
    }

    private void UpdateClock()
    {
        long left = store.Remaining;
        ClockText.Text = left >= 3600 ? $"{left / 3600}:{left / 60 % 60:00}:{left % 60:00}" : $"{left / 60:00}:{left % 60:00}";
        if (LoginView.Visibility != Visibility.Visible) return;
        int wait = store.WaitSeconds;
        LoginButton.IsEnabled = !working && wait == 0;
        LoginButton.Content = wait > 0 ? Ui.T($"Повтор через {wait} с", $"Retry in {wait}s")
            : FindResource(store.Exists ? "Ui.Unlock" : "Ui.CreateVault");
    }

    private void Login()
    {
        Warn("");
        SecurityView.Visibility = SecurityButton.Visibility = Visibility.Collapsed;
        AddView.Visibility = ListView.Visibility = LockButton.Visibility = Visibility.Collapsed;
        LoginView.Visibility = Visibility.Visible;
        Modes.Visibility = AgainPanel.Visibility = store.Exists ? Visibility.Collapsed : Visibility.Visible;
        PassMode.Tag = pin ? null : "selected";
        PinMode.Tag = pin ? "selected" : null;
        string label = (string)FindResource(pin ? "Ui.PinMode" : "Ui.Master");
        MasterLabel.Text = label;
        AutomationProperties.SetName(Master, label);
        LoginHint.Text = store.Exists ? Ui.T("Сейф привязан к этому профилю Windows.", "This vault is bound to this Windows profile.") :
            (pin ? Ui.T("От 6 до 12 цифр. PIN проще подобрать, чем длинный пароль.", "6–12 digits. A PIN is easier to guess than a long password.")
                 : Ui.T("Не меньше 12 знаков. Используйте отдельную длинную фразу.", "At least 12 characters. Choose a unique, long passphrase.")) +
            Ui.T(" Понадобится этот профиль Windows. Восстановить доступ без кода нельзя.", " You'll need this Windows profile. There is no recovery if you forget the code.");
        if (store.Emptied) Warn(Ui.T("Записи удалены по заданному лимиту ошибок.", "Entries were erased at the configured failure limit."));
        else if (store.EraseAfter > 0 || store.Failures > 0) Warn(AttemptsLeft());
        UpdateClock();
    }

    private string AttemptsLeft()
    {
        if (store.EraseAfter > 0)
            return Ui.T($"До удаления записей осталось попыток: {store.EraseAfter - store.Failures}.",
                $"Attempts before erasure: {store.EraseAfter - store.Failures}.");
        return Ui.T($"Ошибок подряд: {store.Failures}. Удаление выключено.",
            $"Consecutive failures: {store.Failures}. Erasure is off.");
    }

    private void ModeClick(object sender, RoutedEventArgs e)
    {
        if (working || store.Exists) return;
        pin = sender == PinMode;
        Master.Clear();
        Again.Clear();
        Login();
        Master.Focus();
    }

    private async void UnlockClick(object sender, RoutedEventArgs e)
    {
        if (working || !LoginButton.IsEnabled || store.Faulted) return;
        using var master = Master.SecurePassword;
        using var again = Again.SecurePassword;
        if (master.Length == 0) { Master.Focus(); return; }
        if (!store.Exists && !VaultStore.Match(master, again))
        {
            Warn(Ui.T("Введённые значения не совпадают.", "The two entries do not match."));
            return;
        }
        working = true;
        LoginView.IsEnabled = false;
        Master.Clear();
        Again.Clear();
        Warn("");
        try
        {
            bool ok = await store.UnlockAsync(master, pin);
            if (closed) return;
            if (ok) Ready();
            else if (store.Emptied) Warn(Ui.T("Записи удалены по заданному лимиту ошибок.", "Entries were erased at the configured failure limit."));
            else if (store.Exists) Warn(Ui.T("Код не принят. ", "Code rejected. ") + AttemptsLeft());
            else Warn(pin ? Ui.T("Введите от 6 до 12 цифр.", "Enter 6 to 12 digits.") : Ui.T("Введите не менее 12 знаков.", "Enter at least 12 characters."));
        }
        catch (Exception ex) when (VaultStore.IsError(ex))
        {
            store.Lock();
            if (store.Faulted) FailClosed();
            else Warn(Ui.T("Не удалось открыть сейф. Проверьте доступ к файлу и профиль Windows.", "Can't open the vault. Check the file and Windows profile."));
        }
        finally
        {
            working = false;
            if (!closed) { LoginView.IsEnabled = true; UpdateClock(); FocusFirst(); }
        }
    }

    private void Ready()
    {
        LoginView.Visibility = Visibility.Collapsed;
        LockButton.Visibility = Visibility.Visible;
        UpdateClock();
        if (pendingSelection) ShowEntry(null);
        else ShowList();
    }

    private void LockClick(object sender, RoutedEventArgs e) => store.Lock();

    private void SecurityClick(object sender, RoutedEventArgs e)
    {
        if (!store.Unlocked) return;
        Warn("");
        SecurityButton.Visibility = ListView.Visibility = Visibility.Collapsed;
        SecurityView.Visibility = Visibility.Visible;
        EraseCheck.IsChecked = store.EraseAfter > 0;
        EraseCount.Text = (store.EraseAfter == 0 ? 10 : store.EraseAfter).ToString();
    }

    private void SaveSecurity(object sender, RoutedEventArgs e)
    {
        int limit = 0;
        if (EraseCheck.IsChecked == true)
        {
            if (!int.TryParse(EraseCount.Text, out limit) || limit is < 5 or > 100)
            { Warn(Ui.T("Введите число от 5 до 100.", "Enter a number from 5 to 100.")); return; }
            if (limit != store.EraseAfter && new ConfirmWindow(this,
                Ui.T($"После {limit} ошибок подряд все пароли в этом сейфе будут удалены без возможности отмены. Включить удаление?",
                    $"After {limit} consecutive failures, all passwords in this vault will be erased. This cannot be undone. Enable erasure?"),
                Ui.T("Включить удаление", "Enable erasure")).ShowDialog() != true) return;
        }
        if (!store.Unlocked) return;
        try { store.SetEraseLimit(limit); ShowList(); }
        catch (Exception ex) when (VaultStore.IsError(ex)) { Warn(Ui.T("Не удалось сохранить настройки.", "Failed to save settings.")); }
    }

    private void ShowList()
    {
        if (!store.Unlocked) return;
        Warn("");
        SecurityView.Visibility = AddView.Visibility = Visibility.Collapsed;
        SecurityButton.Visibility = Visibility.Visible;
        ListView.Visibility = Visibility.Visible;
        pendingSelection = false;
        edit = null;
        NameField.Clear();
        Value.Clear();
        TargetHint.Text = canInsert
            ? Ui.T("Выберите запись для ввода в исходное поле пароля. Проверьте сайт или приложение.", "Select an entry to fill the original password field. Verify the app or website.")
            : Ui.T("Для вставки вызовите круг из поля пароля. В обычное поле пароль не вводится.", "Open the wheel from a password field to insert. Plain text fields are blocked.");
        Fill();
    }

    private void FindChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized && !closed && store.Unlocked && ListView.Visibility == Visibility.Visible) Fill();
    }

    private static string TimeLabel(long ticks)
    {
        if (ticks == 0) return Ui.T("Навсегда", "Forever");
        var local = new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
        return Ui.T("до ", "until ") + local.ToString(local.Date == DateTime.Today ? "HH:mm:ss" : "dd.MM.yyyy HH:mm");
    }

    private void Fill()
    {
        Entries.Children.Clear();
        try
        {
            var rows = store.List();
            Find.Visibility = rows.Count > 5 || Find.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var row in rows.Where(r => r.Name.Contains(Find.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                var layout = new DockPanel();
                var pencil = new Button { Style = (Style)FindResource("Symbol"), Content = "\uE70F", ToolTip = Ui.T("Изменить срок или пароль", "Edit password or lifetime") };
                pencil.Click += (_, _) => ShowEntry(row);
                DockPanel.SetDock(pencil, Dock.Right);
                layout.Children.Add(pencil);
                var labels = new StackPanel();
                labels.Children.Add(new TextBlock { Text = row.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                labels.Children.Add(new TextBlock { Text = TimeLabel(row.Expires), FontSize = 12, Foreground = (Brush)FindResource("Mute") });
                var choose = new Button { Content = labels, Style = (Style)FindResource("FlyoutButton"), Height = 50 };
                AutomationProperties.SetName(choose, row.Name);
                choose.Click += (_, _) =>
                {
                    if (!canInsert) { ShowEntry(row); return; }
                    if (!store.Unlocked || store.Remaining == 0 || !IsActive) return;
                    Selected = row.Id;
                    Close();
                };
                layout.Children.Add(choose);
                Entries.Children.Add(layout);
            }
            Empty.Visibility = Entries.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Empty.Text = (string)FindResource(rows.Count > 0 ? "Ui.NoResults" : "Ui.EmptySafe");
        }
        catch (Exception ex) when (VaultStore.IsError(ex))
        {
            store.Lock();
            Warn(Ui.T("Не удалось проверить записи.", "Entry verification failed."));
        }
    }

    private void ShowEntry(VaultStore.Row? row)
    {
        Warn("");
        SecurityButton.Visibility = ListView.Visibility = Visibility.Collapsed;
        AddView.Visibility = Visibility.Visible;
        edit = row?.Id;
        DeleteButton.Visibility = edit.HasValue ? Visibility.Visible : Visibility.Collapsed;
        NameField.Text = row?.Name ?? "";
        if (!pendingSelection)
        {
            Value.Clear();
            InputHint.Text = edit.HasValue
                ? Ui.T("Оставьте поле пустым, чтобы сохранить пароль. Срок начнётся заново.", "Leave blank to keep the current password. The timer will restart.")
                : Ui.T("Одна строка, до 512 символов.", "One line, up to 512 characters.");
        }
        Lifetime.Set(row == null ? retention : row.Expires == 0 ? 0 :
            Math.Max(1, (long)Math.Ceiling((new DateTime(row.Expires, DateTimeKind.Utc) - DateTime.UtcNow).TotalSeconds)));
        NameField.Focus();
    }

    private void AddClick(object sender, RoutedEventArgs e) => ShowEntry(null);
    private void BackClick(object sender, RoutedEventArgs e) => ShowList();

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (!store.Unlocked) return;
        if (!Lifetime.TryRead(out long seconds)) { Warn((string)FindResource("Ui.InvalidTime")); return; }
        if (string.IsNullOrWhiteSpace(NameField.Text)) { Warn(Ui.T("Введите название.", "Enter a name.")); return; }
        using var value = Value.SecurePassword;
        var bytes = VaultStore.Read(value);
        try
        {
            if (edit is Guid id && bytes.Length == 0)
                store.Use(id, previous => store.Save(NameField.Text, previous, seconds, id));
            else
            {
                if (!VaultStore.SafeLine(MemoryMarshal.Cast<byte, char>(bytes)))
                { Warn(Ui.T("Нужен пароль в одну строку.", "Enter a single-line password.")); return; }
                store.Save(NameField.Text, bytes, seconds, edit);
            }
            if (pendingSelection && IsVisible) Close();
            else ShowList();
        }
        catch (Exception ex) when (VaultStore.IsError(ex))
        { Warn(Ui.T("Не удалось сохранить. Проверьте срок и доступ к Data.", "Could not save. Check the duration and Data folder.")); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (edit is not Guid id || !store.Unlocked) return;
        var confirm = new ConfirmWindow(this, Ui.T("Удалить пароль из сейфа?", "Delete password from the vault?"), (string)FindResource("Ui.Delete"));
        if (confirm.ShowDialog() != true || !store.Unlocked) return;
        try { store.Delete(id); ShowList(); }
        catch (Exception ex) when (VaultStore.IsError(ex)) { Warn(Ui.T("Удалить запись не удалось.", "Could not delete the entry.")); }
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (SecurityView.Visibility == Visibility.Visible || AddView.Visibility == Visibility.Visible && !pendingSelection) ShowList();
            else Close();
        }
        else if (e.Key == Key.Enter && !e.IsRepeat && Keyboard.FocusedElement is PasswordBox or TextBox)
        {
            e.Handled = true;
            if (LoginView.Visibility == Visibility.Visible) UnlockClick(this, e);
            else if (AddView.Visibility == Visibility.Visible) SaveClick(this, e);
        }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && ListView.Visibility == Visibility.Visible)
        { ShowEntry(null); e.Handled = true; }
    }
}
