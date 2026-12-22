using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CBSharp;

internal partial class VaultWindow : Window
{
    private readonly VaultStore store;
    private readonly long retention;
    private readonly bool canInsert;
    private readonly string? target;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool pin, pendingSelection, working, closed;
    private Guid? edit;
    internal Guid? Selected { get; private set; }
    internal bool Copied { get; private set; }
    internal Func<IntPtr, VaultStore, Guid, Task<bool>> CopySecret { get; init; } = SecretClipboard.CopyAsync;
    // Stores the new session length. Returns false if it could not be saved.
    internal Func<long, bool>? SaveSession { get; init; }
    private enum CodeTask { Change, Export, Import }
    private CodeTask task;
    private bool nextPin, manual;
    private string importFile = "", shown = "";

    internal VaultWindow(VaultStore store, long retention, bool canInsert, string? selectedText = null, bool copied = false, string? target = null)
    {
        this.store = store;
        this.retention = retention;
        this.canInsert = canInsert;
        this.target = target;
        InitializeComponent();
        Session.Forever.Visibility = Visibility.Collapsed;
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
        PreviewKeyDown += (_, _) => Active();
        PreviewMouseDown += (_, _) => Active();
        PreviewMouseWheel += (_, _) => Active();
        Loaded += (_, _) =>
        {
            store.Changed += StoreChanged;
            timer.Start();
            Activation.Take(this);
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
        else if (CodeView.Visibility == Visibility.Visible) (task == CodeTask.Export ? Next : Current).Focus();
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
        ClearCodes();
        NameField.Clear();
        ClearSecret();
        Entries.Children.Clear();
        Find.Clear();
        edit = null;
        pendingSelection = false;
    }

    private void ClearCodes()
    {
        Current.Clear();
        Next.Clear();
        NextAgain.Clear();
    }

    private void ClearSecret()
    {
        Plain.Clear();
        shown = "";
        Conceal();
        Value.Clear();
    }

    private void Conceal()
    {
        if (Plain.Text != shown) Value.Password = Plain.Text;
        Plain.Clear();
        shown = "";
        Plain.Visibility = Visibility.Collapsed;
        Value.Visibility = Visibility.Visible;
        RevealButton.Content = "\uE7B3";
        RevealButton.SetResourceReference(ToolTipProperty, "Ui.Reveal");
    }

    // The visible text goes back to the masked field only if it was edited. An
    // untouched saved password stays blank there, which means "keep the current one".
    private void RevealClick(object sender, RoutedEventArgs e)
    {
        if (Plain.Visibility == Visibility.Visible) { Conceal(); Value.Focus(); return; }
        if (!store.Unlocked) return;
        string text = Value.Password;
        try
        {
            if (text.Length == 0 && edit is Guid id)
                store.Use(id, secret => text = new string(MemoryMarshal.Cast<byte, char>(secret)));
        }
        catch (Exception ex) when (VaultStore.IsError(ex)) { Warn(Ui.T("Не удалось показать пароль.", "Could not show the password.")); return; }
        shown = text;
        Plain.Text = text;
        Value.Visibility = Visibility.Collapsed;
        Plain.Visibility = Visibility.Visible;
        RevealButton.Content = "\uED1A";
        RevealButton.SetResourceReference(ToolTipProperty, "Ui.Conceal");
        Plain.Focus();
        Plain.CaretIndex = text.Length;
    }

    private async void CopyRow(Guid id)
    {
        if (working || !store.Unlocked) return;
        working = true;
        try
        {
            if (await CopySecret(new WindowInteropHelper(this).Handle, store, id)) Copied = true;
            else Warn(Ui.T("Буфер обмена занят. Повторите попытку.", "The clipboard is busy. Try again."));
        }
        catch (Exception ex) when (VaultStore.IsError(ex)) { Warn(Ui.T("Не удалось скопировать пароль.", "Could not copy the password.")); }
        finally { working = false; }
        if (Copied && !closed) Close();
    }

    private void Warn(string message, bool problem = true)
    {
        Warning.Foreground = problem ? new SolidColorBrush(Color.FromRgb(255, 181, 169)) : (Brush)FindResource("Accent");
        Warning.Text = message;
        Warning.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FailClosed()
    {
        CodeView.Visibility = SecurityView.Visibility = SecurityButton.Visibility = LoginView.Visibility = AddView.Visibility = ListView.Visibility = SessionBar.Visibility = Visibility.Collapsed;
        ClearFields();
        Warn(Ui.T("Не удалось открыть сейф. Закройте программы, которые могут держать папку Data, и откройте сейф ещё раз. Если не помогло, проверьте профиль Windows. Исходный файл сохранён.",
            "Vault unavailable. Close any program that may be using the Data folder and open the vault again. If that does not help, check your Windows profile. The original file was kept."));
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
            if (Warning.Visibility != Visibility.Visible)
                Warn(manual ? Ui.T("Вы закрыли сейф. Чтобы продолжить, введите код.", "You locked the vault. Enter the code to continue.")
                    : Ui.T("Сейф закрылся сам: в окне не было действий. Время можно изменить после входа.", "The vault locked itself after inactivity. You can change the time after unlocking."), false);
            Master.Focus();
        }
        else if (ListView.Visibility == Visibility.Visible) Fill();
        else if (edit.HasValue && !store.Contains(edit.Value))
        {
            ShowList();
            Warn(Ui.T("Срок записи истёк.", "Entry expired."));
        }
    }

    private void Active()
    {
        store.Touch();
        UpdateClock();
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
        CodeView.Visibility = SecurityView.Visibility = SecurityButton.Visibility = Visibility.Collapsed;
        AddView.Visibility = ListView.Visibility = SessionBar.Visibility = Visibility.Collapsed;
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
        else if (store.Restored) Warn(Ui.T("Файл сейфа был повреждён или удалён. Записи восстановлены из копии.", "The vault file was damaged or missing. Entries were restored from the copy."));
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
        if (!store.Exists && VaultStore.CheckCode(master, pin) is var issue and not VaultStore.CodeIssue.None)
        {
            Warn(Explain(issue, pin));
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
            else Warn(Ui.T("Код не принят. ", "Code rejected. ") + AttemptsLeft());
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

    private static string Explain(VaultStore.CodeIssue issue, bool pin) => issue == VaultStore.CodeIssue.Weak
        ? pin ? Ui.T("Такой PIN легко угадать. Не используйте повторы и цифры подряд.", "This PIN is easy to guess. Avoid repeated or consecutive digits.")
            : Ui.T("Такой пароль легко угадать. Возьмите фразу из нескольких слов.", "This password is easy to guess. Use a phrase of several words.")
        : pin ? Ui.T("Введите от 6 до 12 цифр.", "Enter 6 to 12 digits.") : Ui.T("Введите не менее 12 знаков.", "Enter at least 12 characters.");

    private void Ready()
    {
        LoginView.Visibility = Visibility.Collapsed;
        SessionBar.Visibility = Visibility.Visible;
        UpdateClock();
        if (pendingSelection) ShowEntry(null);
        else ShowList();
    }

    private void ClockClick(object sender, RoutedEventArgs e)
    {
        if (AddView.Visibility == Visibility.Visible)
        {
            // Leaving the form would lose what has been typed.
            Warn(Ui.T("Сначала сохраните запись или вернитесь к списку. Потом нажмите на время ещё раз.", "Save the entry or go back to the list first. Then select the time again."));
            return;
        }
        if (SecurityView.Visibility != Visibility.Visible) SecurityClick(sender, e);
        if (SecurityView.Visibility != Visibility.Visible) return;
        Session.Amount.Focus();
        Session.Amount.SelectAll();
    }

    private void LockClick(object sender, RoutedEventArgs e)
    {
        manual = true;
        try { store.Lock(); }
        finally { manual = false; }
    }

    private void SecurityClick(object sender, RoutedEventArgs e)
    {
        if (!store.Unlocked || working) return;
        Warn("");
        ClearCodes();
        CodeView.Visibility = SecurityButton.Visibility = ListView.Visibility = Visibility.Collapsed;
        SecurityView.Visibility = Visibility.Visible;
        Session.Set(store.SessionSeconds);
        EraseCheck.IsChecked = store.EraseAfter > 0;
        EraseCount.Text = (store.EraseAfter == 0 ? 10 : store.EraseAfter).ToString();
    }

    private void SaveSecurity(object sender, RoutedEventArgs e)
    {
        if (!Session.TryRead(out long session) || session == 0)
        { Warn(Ui.T("Укажите время от 1 секунды.", "Enter a time of at least one second.")); return; }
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
        try
        {
            if (session != store.SessionSeconds)
            {
                if (SaveSession?.Invoke(session) == false) { Warn(Ui.T("Не удалось сохранить настройки.", "Failed to save settings.")); return; }
                store.SetSession(session);
            }
            if (limit != store.EraseAfter) store.SetEraseLimit(limit);
            Active();
            ShowList();
        }
        catch (Exception ex) when (VaultStore.IsError(ex)) { Warn(Ui.T("Не удалось сохранить настройки.", "Failed to save settings.")); }
    }

    private void ChangeCodeClick(object sender, RoutedEventArgs e) => ShowCode(CodeTask.Change);
    private void ExportClick(object sender, RoutedEventArgs e) => ShowCode(CodeTask.Export);
    private void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Ui.T("Импорт паролей Pass Safe", "Import Pass Safe entries"), Filter = TransferFilter };
        if (dialog.ShowDialog(this) == true && !closed && store.Unlocked) ShowImport(dialog.FileName);
    }

    private static string TransferFilter => Ui.T("Пароли Pass Safe|*.cbvx", "Pass Safe entries|*.cbvx");
    internal void ShowImport(string file) { importFile = file; ShowCode(CodeTask.Import); }

    private void ShowCode(CodeTask selected)
    {
        if (!store.Unlocked) return;
        task = selected;
        nextPin = task == CodeTask.Change && store.IsPin;
        Warn("");
        ClearCodes();
        SecurityView.Visibility = Visibility.Collapsed;
        CodeView.Visibility = Visibility.Visible;
        CurrentPanel.Visibility = task == CodeTask.Export ? Visibility.Collapsed : Visibility.Visible;
        NextPanel.Visibility = task == CodeTask.Import ? Visibility.Collapsed : Visibility.Visible;
        NextModes.Visibility = task == CodeTask.Change ? Visibility.Visible : Visibility.Collapsed;
        CodeTitle.Text = task switch
        {
            CodeTask.Change => Ui.T("Смена кода сейфа", "Change the vault code"),
            CodeTask.Export => Ui.T("Экспорт паролей", "Export passwords"),
            _ => Ui.T("Импорт паролей", "Import passwords")
        };
        CurrentLabel.Text = task == CodeTask.Import ? Ui.T("Пароль файла", "File password") : Ui.T("Текущий код", "Current code");
        AutomationProperties.SetName(Current, CurrentLabel.Text);
        CodeButton.SetResourceReference(ContentProperty, task == CodeTask.Change ? "Ui.Save" : task == CodeTask.Export ? "Ui.Export" : "Ui.Import");
        MarkNext();
        FocusFirst();
    }

    private void MarkNext()
    {
        NextPass.Tag = nextPin ? null : "selected";
        NextPin.Tag = nextPin ? "selected" : null;
        NextLabel.Text = task == CodeTask.Export ? Ui.T("Пароль для файла", "Password for the file")
            : nextPin ? Ui.T("Новый PIN-код", "New PIN") : Ui.T("Новый мастер-пароль", "New master password");
        AutomationProperties.SetName(Next, NextLabel.Text);
        CodeHint.Text = task switch
        {
            CodeTask.Export => Ui.T("Файл откроется и на другом компьютере. Его защищает только этот пароль, поэтому возьмите длинную фразу от 12 знаков.",
                "The file also opens on another computer. This password is its only protection, so use a long phrase of at least 12 characters."),
            CodeTask.Import => Ui.T("Введите пароль, заданный при экспорте. Записи, которые уже есть в сейфе, не изменятся.",
                "Enter the password chosen during export. Entries already in the vault will not change."),
            _ => nextPin ? Ui.T("От 6 до 12 цифр. PIN проще подобрать, чем длинный пароль.", "6–12 digits. A PIN is easier to guess than a long password.")
                : Ui.T("Не меньше 12 знаков. Используйте отдельную длинную фразу.", "At least 12 characters. Choose a unique, long passphrase.")
        };
    }

    private void NextModeClick(object sender, RoutedEventArgs e)
    {
        if (working) return;
        nextPin = sender == NextPin;
        Next.Clear();
        NextAgain.Clear();
        Warn("");
        MarkNext();
        (Current.SecurePassword.Length == 0 ? Current : Next).Focus();
    }

    private async void CodeClick(object sender, RoutedEventArgs e)
    {
        if (working || !store.Unlocked) return;
        using var current = Current.SecurePassword;
        using var next = Next.SecurePassword;
        using var again = NextAgain.SecurePassword;
        if (task != CodeTask.Export && current.Length == 0) { Current.Focus(); return; }
        string file = importFile;
        if (task != CodeTask.Import)
        {
            if (VaultStore.CheckCode(next, nextPin) is var issue and not VaultStore.CodeIssue.None) { Warn(Explain(issue, nextPin)); Next.Focus(); return; }
            if (!VaultStore.Match(next, again)) { Warn(Ui.T("Введённые значения не совпадают.", "The two entries do not match.")); NextAgain.Focus(); return; }
        }
        if (task == CodeTask.Export)
        {
            var dialog = new SaveFileDialog { Title = Ui.T("Экспорт паролей Pass Safe", "Export Pass Safe entries"), Filter = TransferFilter,
                FileName = $"PassSafe-{DateTime.Today:yyyy-MM-dd}.cbvx", DefaultExt = ".cbvx", OverwritePrompt = true };
            if (dialog.ShowDialog(this) != true || closed || !store.Unlocked) return;
            file = dialog.FileName;
        }
        await RunCode(current, next, file);
    }

    internal async Task RunCode(SecureString current, SecureString next, string file)
    {
        working = true;
        CodeView.IsEnabled = false;
        Warn("");
        string? done = null, problem = null;
        try
        {
            switch (task)
            {
                case CodeTask.Change:
                    if (await store.ChangeCodeAsync(current, next, nextPin)) done = Ui.T("Код изменён. Старый больше не подходит.", "Code changed. The old one no longer works.");
                    else problem = Ui.T("Текущий код не подошёл.", "The current code is wrong.");
                    break;
                case CodeTask.Export:
                    int count = await store.ExportAsync(file, next);
                    done = Ui.T($"Экспортировано записей: {count}.", $"Entries exported: {count}.");
                    break;
                default:
                    if (await store.ImportAsync(file, current) is int added)
                        done = added == 0 ? Ui.T("Новых записей в файле нет.", "The file has no new entries.") : Ui.T($"Добавлено записей: {added}.", $"Entries added: {added}.");
                    else problem = Ui.T("Пароль файла не подошёл.", "The file password is wrong.");
                    break;
            }
        }
        catch (Exception ex) when (VaultStore.IsError(ex))
        {
            problem = task == CodeTask.Import ? Ui.T("Не удалось прочитать файл. Проверьте, что он создан экспортом Pass Safe.", "Could not read the file. Make sure it was exported from Pass Safe.")
                : Ui.T("Не удалось записать файл. Проверьте доступ к папке и свободное место.", "Could not write the file. Check folder access and free space.");
        }
        finally
        {
            working = false;
            CodeView.IsEnabled = true;
        }
        if (closed || !store.Unlocked) return;
        if (done != null) { ShowList(); Warn(done, false); return; }
        Current.Clear();
        Warn(problem!);
        FocusFirst();
    }

    private void ShowList()
    {
        if (!store.Unlocked) return;
        Warn("");
        CodeView.Visibility = SecurityView.Visibility = AddView.Visibility = Visibility.Collapsed;
        ClearCodes();
        SecurityButton.Visibility = Visibility.Visible;
        ListView.Visibility = Visibility.Visible;
        pendingSelection = false;
        edit = null;
        NameField.Clear();
        ClearSecret();
        TargetHint.Text = !canInsert
            ? Ui.T("Для вставки вызовите круг из поля пароля. Если поле не распознано, скопируйте пароль кнопкой справа.", "Open the wheel from a password field to insert. If the field is not recognized, copy the password with the button on the right.")
            : target != null ? Ui.T($"Пароль будет введён сюда: {target}. Проверьте адрес сайта и выберите запись.", $"The password goes to: {target}. Check the website address, then select an entry.")
            : Ui.T("Выберите запись для ввода в исходное поле пароля. Проверьте сайт или приложение.", "Select an entry to fill the original password field. Verify the app or website.");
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
                var pencil = new Button { Style = (Style)FindResource("Symbol"), Content = "\uE70F", ToolTip = Ui.T("Показать или изменить", "Show or edit") };
                AutomationProperties.SetName(pencil, Ui.T("Изменить ", "Edit ") + row.Name);
                pencil.Click += (_, _) => ShowEntry(row);
                DockPanel.SetDock(pencil, Dock.Right);
                layout.Children.Add(pencil);
                var copy = new Button { Style = (Style)FindResource("Symbol"), Content = "\uE8C8",
                    ToolTip = Ui.T($"Скопировать. Буфер очистится через {SecretClipboard.Seconds} секунд", $"Copy. The clipboard is cleared after {SecretClipboard.Seconds} seconds") };
                AutomationProperties.SetName(copy, Ui.T("Скопировать ", "Copy ") + row.Name);
                copy.Click += (_, _) => CopyRow(row.Id);
                DockPanel.SetDock(copy, Dock.Right);
                layout.Children.Add(copy);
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
            ClearSecret();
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
        Conceal();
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
            if (CodeView.Visibility == Visibility.Visible && !working) SecurityClick(this, e);
            else if (SecurityView.Visibility == Visibility.Visible || AddView.Visibility == Visibility.Visible && !pendingSelection) ShowList();
            else Close();
        }
        else if (e.Key == Key.Enter && !e.IsRepeat && Keyboard.FocusedElement is PasswordBox or TextBox)
        {
            e.Handled = true;
            if (LoginView.Visibility == Visibility.Visible) UnlockClick(this, e);
            else if (AddView.Visibility == Visibility.Visible) SaveClick(this, e);
            else if (CodeView.Visibility == Visibility.Visible) CodeClick(this, e);
        }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && ListView.Visibility == Visibility.Visible)
        { ShowEntry(null); e.Handled = true; }
    }
}
