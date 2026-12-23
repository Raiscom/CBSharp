using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CBSharp;

public partial class MainWindow : Window
{
    internal sealed record Row(Clip Item, int Index)
    {
        public string Number => (Index + 1).ToString("00");
        public string Pin => Item.Pinned ? "★" : "";
    }

    private readonly LibraryStore store;
    private readonly DispatcherTimer toast = new();
    private List<(int Index, Clip Item)> removed = [];
    private Library library;
    private string? failure;
    private Clip? editing;
    private (string, string, string, bool) before;
    private (string, string, string, bool) Draft => (NameField.Text, BodyField.Text, GroupField.Text, PinField.IsChecked == true);
    private string? group;
    private bool pinned, syncing, exiting, preferences;
    private int dialogs;
    private Shortcut proposed = Shortcut.Default;
    private List<Row> rows = [];
    internal Library Data => library;
    internal bool CanSummon => dialogs == 0 && !exiting && !(preferences && KeyField.IsKeyboardFocused);
    internal Hotkey? Hotkey { get; set; }
    internal Action? HotkeyChanged { get; set; }
    internal Autostart Startup { get; set; } = new();
    internal UpdateState? Updates { get; set; }
    internal Action? UpdateRequested { get; set; }
    internal Action? HelpRequested { get; set; }
    internal bool HasDialog => dialogs != 0;
    private void UpdateClick(object sender, RoutedEventArgs e) => UpdateRequested?.Invoke();
    private void HelpClick(object sender, RoutedEventArgs e) => HelpRequested?.Invoke();
    internal void RefreshUpdates()
    {
        UpdateButton.Content = Updates?.Label ?? Ui.T("Проверить сейчас", "Check now");
        UpdateButton.IsEnabled = Updates?.Busy != true;
    }

    internal Action? ShowPreview { get; set; }
    internal Action? ShowSafe { get; set; }
    internal Action<long>? SessionChanged { get; set; }
    private void OpenSafeClick(object sender, RoutedEventArgs e) => ShowSafe?.Invoke();
    internal bool SaveVaultSession(long seconds)
    {
        if (!Commit(library with { VaultSessionSeconds = seconds })) return false;
        // The vault can be opened from the settings. Saving them later must not bring the old value back.
        if (preferences) Session.Set(seconds);
        return true;
    }

    internal void PostponeUpdate(Version version)
    {
        if (library.PostponedUpdate != version.ToString()) Commit(library with { PostponedUpdate = version.ToString() });
    }

    internal void MarkVersionSeen()
    {
        if (library.SeenVersion != Updater.Current.ToString()) Commit(library with { SeenVersion = Updater.Current.ToString() });
    }

    // Both return the reason if the entry was not saved.
    internal string? SaveSelection(Clip item)
    {
        if (!Commit(library.Upsert(item) with { RecentFolder = item.Group })) return failure;
        Refresh(editing?.Id, keepDraft: true);
        return null;
    }

    internal string? UpdateEntry(Clip item)
    {
        if (library.Items.All(x => x.Id != item.Id)) return Ui.T("Этой записи больше нет в библиотеке.", "This entry is no longer in the library.");
        bool open = editing?.Id == item.Id;
        if (open && Draft != before)
            return Ui.T("Эта запись открыта в редакторе, и в ней есть несохранённые изменения. Сначала сохраните или отмените их.",
                "This entry is open in the editor with unsaved changes. Save or cancel them first.");
        if (!Commit(library.Upsert(item))) return failure;
        if (open)
        {
            // Otherwise the next save in the editor would bring the old text back.
            editing = item;
            NameField.Text = item.Title;
            BodyField.Text = item.Body;
            before = Draft;
        }
        Refresh(editing?.Id, keepDraft: true);
        MarkExamples();
        return null;
    }

    internal void ShowOwnedDialog(Window dialog)
    {
        if (dialogs != 0) return;
        dialogs++;
        try { dialog.ShowDialog(); }
        finally { dialogs--; }
    }

    internal MainWindow(Library data, LibraryStore store)
    {
        this.store = store;
        library = data;
        Ui.Apply(data.Language);
        InitializeComponent();
        Session.Forever.Visibility = Visibility.Collapsed;
        InitAppearance();
        Deactivated += (_, _) => CloseFolders();
        LocationChanged += (_, _) => CloseFolders();
        SizeChanged += (_, _) => CloseFolders();
        SourceInitialized += (_, _) =>
        {
            int enabled = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref enabled, sizeof(int));
        };
        toast.Tick += (_, _) => Dismiss();
        StorageHint.Text = store.FileName;
        StorageHint.ToolTip = store.FileName;
        Refresh();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int enabled, int size);

    internal bool ChangeLayout(MenuLayout layout)
    {
        if (layout == library.Layout) return true;
        if (!Commit(library with { Layout = layout })) return false;
        MarkLayout();
        HotkeyChanged?.Invoke();
        return true;
    }

    private void MarkLayout()
    {
        FolderMode.Tag = library.Layout == MenuLayout.Folders ? "selected" : null;
        DirectMode.Tag = library.Layout == MenuLayout.Direct ? "selected" : null;
        MapMode.Tag = library.Layout == MenuLayout.Map ? "selected" : null;
    }

    private void LayoutClick(object sender, RoutedEventArgs e) =>
        ChangeLayout(sender == MapMode ? MenuLayout.Map : sender == DirectMode ? MenuLayout.Direct : MenuLayout.Folders);

    private void PreviewClick(object sender, RoutedEventArgs e) => ShowPreview?.Invoke();

    internal void PreviewEntry(Clip entry)
    {
        Open();
        if (!CanLeave()) return;
        group = null;
        preferences = pinned = false;
        syncing = true;
        Search.Clear();
        syncing = false;
        Refresh(entry.Id);
    }

    internal void Open()
    {
        if (dialogs > 0) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void OpenNew()
    {
        Open();
        if (dialogs == 0) NewEntry();
    }

    internal void OpenPreferences()
    {
        Open();
        if (dialogs == 0) ShowPreferences();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (exiting) return;
        e.Cancel = true;
        if (dialogs == 0) { CloseFolders(); Hide(); } // Keep an unfinished draft until the editor is opened again.
    }

    internal void RequestExit() => TryExit(() => true);

    internal bool TryExit(Func<bool> prepare)
    {
        if (dialogs != 0 || !CanLeave() || !prepare()) return false;
        exiting = true;
        Application.Current.Shutdown();
        return true;
    }

    internal bool Confirm(string message, string action)
    {
        dialogs++;
        try
        {
            return new ConfirmWindow(this, message, action).ShowDialog() == true;
        }
        finally { dialogs--; }
    }

    private bool CanLeave() => Draft == before || Confirm(Ui.T("Отменить несохранённые изменения записи?", "Discard unsaved changes to this entry?"), Ui.T("Сбросить", "Discard"));

    private bool Commit(Library candidate)
    {
        try
        {
            store.Save(candidate);
            library = candidate;
            return true;
        }
        catch (Exception ex) when (LibraryStore.IsFileError(ex))
        {
            failure = ex is InvalidDataException ? ex.Message : Ui.T("Не удалось записать файл. Проверьте доступ к папке Data и свободное место.", "Could not write the file. Check access to the Data folder and available disk space.");
            Report(failure);
            return false;
        }
    }

    internal void Report(string message) => Report(message, false);

    private void Report(string message, bool undo)
    {
        toast.Stop();
        toast.Interval = TimeSpan.FromSeconds(undo ? 10 : 4);
        UndoButton.Visibility = undo ? Visibility.Visible : Visibility.Collapsed;
        MessageText.Text = message;
        Message.Visibility = Visibility.Visible;
        toast.Start();
    }

    private void Dismiss()
    {
        toast.Stop();
        Message.Visibility = Visibility.Collapsed;
    }

    private void DismissClick(object sender, RoutedEventArgs e) => Dismiss();

    private void Refresh(Guid? id = null, bool keepDraft = false)
    {
        if (group != null && !library.Groups().Contains(group, Library.Comparer)) group = null;
        RefreshShortcut();
        MarkLayout();
        GroupCaption.Text = pinned ? Ui.T("Закреплённые", "Pinned") : group ?? Ui.T("Все записи", "All entries");
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearSearch.Visibility = Search.Text.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        var positions = library.Filter(null, false, "").Select((item, i) => (item.Id, i)).ToDictionary(x => x.Id, x => x.i);
        rows = library.Filter(group, pinned, Search.Text).Select(c => new Row(c, positions[c.Id])).ToList();
        var match = rows.FirstOrDefault(x => x.Item.Id == id);
        if (match == null && !keepDraft) match = rows.FirstOrDefault();
        syncing = true;
        Entries.ItemsSource = rows;
        Entries.SelectedItem = match;
        if (match != null) Entries.ScrollIntoView(match);
        syncing = false;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = library.Items.Count == 0 ? Ui.T("Добавьте первую запись", "Add your first entry") : Ui.T("Нет совпадений", "No matches");
        if (!keepDraft && !preferences) LoadItem(match?.Item);
        UpdateArrows();
    }

    private void UpdateArrows()
    {
        int i = Entries.SelectedIndex;
        bool canMove = !preferences && i >= 0 && Search.Text.Length == 0;
        Raise.IsEnabled = canMove && i > 0 && rows[i - 1].Item.Pinned == rows[i].Item.Pinned;
        Lower.IsEnabled = canMove && i + 1 < rows.Count && rows[i + 1].Item.Pinned == rows[i].Item.Pinned;
    }

    internal void RefreshShortcut()
    {
        RefreshUpdates();
        ShortcutBadge.Text = (Hotkey?.Active ?? library.Shortcut).ToString();
        if (preferences && proposed == library.Shortcut)
            KeyHint.Text = Ui.T("В поле нажмите сочетание с Ctrl или Alt. Можно добавить Shift.", "Press a shortcut using Ctrl or Alt. You can also use Shift.");
    }

    private void LoadItem(Clip? item)
    {
        LeaveAppearance();
        Dismiss();
        preferences = false;
        Preferences.Visibility = Visibility.Collapsed;
        EditView.Visibility = Visibility.Visible;
        editing = item;
        NameField.Text = item?.Title ?? "";
        GroupField.Text = item?.Group ?? group ?? library.DefaultGroup;
        BodyField.Text = item?.Body ?? "";
        PinField.IsChecked = item?.Pinned ?? pinned;
        DeleteButton.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        before = Draft;
        UpdateText();
        UpdateArrows();
    }

    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || Entries.SelectedItem is not Row row) return;
        if (!CanLeave())
        {
            syncing = true;
            Entries.SelectedItem = rows.FirstOrDefault(r => r.Item.Id == editing?.Id);
            syncing = false;
            return;
        }
        LoadItem(row.Item);
    }

    private void NewEntry()
    {
        if (!CanLeave()) return;
        Entries.SelectedIndex = -1;
        LoadItem(null);
        NameField.Focus();
    }

    private void DraftChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized) UpdateText();
    }

    private void UpdateText()
    {
        NameHint.Visibility = NameField.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        LengthLabel.Text = $"{BodyField.Text.Length:N0} / 64 000";
        var folder = GroupField.Text.Trim();
        BodyField.FontFamily = Library.IsCommandGroup(folder) || Library.Comparer.Equals(folder, Library.Paths) ||
            Library.Comparer.Equals(folder, "Paths") ? Lettering.Code : Lettering.Onest;
    }

    private void Save()
    {
        if (preferences) { ApplySettings(); return; }
        string body = BodyField.Text;
        if (string.IsNullOrWhiteSpace(body)) { Report(Ui.T("Введите текст для вставки.", "Enter the text to insert.")); BodyField.Focus(); return; }
        if (body.Length > CBSharp.Clip.BodyLimit) { Report(Ui.T("Сократите текст до 64 000 символов.", "Shorten the text to 64,000 characters.")); return; }
        string name = NameField.Text.Trim();
        if (name.Length == 0) name = CBSharp.Clip.SuggestTitle(body);
        string category = library.NormalizeGroup(GroupField.Text);
        if (category.Length == 0) category = library.DefaultGroup;
        var item = new Clip(editing?.Id ?? Guid.NewGuid(), name, body, category, PinField.IsChecked == true);
        if (!Commit(library.Upsert(item))) return;
        if (group != null) group = category;
        if (!item.Pinned) pinned = false;
        syncing = true;
        Search.Clear();
        syncing = false;
        Refresh(item.Id);
        NameField.Focus();
        Report(Ui.T("Запись сохранена.", "Entry saved."));
    }

    private void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (editing == null || !Confirm(Ui.T($"Удалить запись «{editing.Title}»?", $"Delete “{editing.Title}”?"), Ui.T("Удалить", "Delete"))) return;
        int previous = Entries.SelectedIndex;
        if (!Remove(item => item.Id == editing.Id)) return;
        Refresh(rows.ElementAtOrDefault(previous + 1)?.Item.Id ?? rows.ElementAtOrDefault(previous - 1)?.Item.Id);
        Report(Ui.T($"Запись «{removed[0].Item.Title}» удалена.", $"“{removed[0].Item.Title}” deleted."), true);
    }

    internal bool Remove(Func<Clip, bool> match)
    {
        var found = library.Items.Select((item, index) => (Index: index, Item: item)).Where(x => match(x.Item)).ToList();
        if (found.Count == 0 || !Commit(library with { Items = library.Items.Where(item => !match(item)).ToList() })) return false;
        removed = found;
        return true;
    }

    private void UndoClick(object sender, RoutedEventArgs e) => Undo();

    // The last deletion can be undone until CB# quits, even after the message is gone.
    internal void Undo()
    {
        if (removed.Count == 0 || !Commit(Samples.Localize(library.Restore(removed), library.Language))) return;
        var id = removed[0].Item.Id;
        int count = removed.Count;
        removed = [];
        bool keep = preferences || Styling || Draft != before;
        if (!keep)
        {
            group = null;
            pinned = false;
            syncing = true;
            Search.Clear();
            syncing = false;
        }
        Refresh(keep ? editing?.Id : id, keep);
        MarkExamples();
        Report(count == 1 ? Ui.T("Запись возвращена.", "Entry restored.") : Ui.T($"Возвращено записей: {count}.", $"Entries restored: {count}."));
    }

    private void MarkExamples() =>
        ClearExamples.Visibility = library.Items.Any(c => c.Example) ? Visibility.Visible : Visibility.Collapsed;

    private void Move(int delta)
    {
        if (editing == null || !(delta < 0 ? Raise : Lower).IsEnabled) return;
        var next = rows[Entries.SelectedIndex + delta].Item;
        if (Commit(library.Move(editing, next))) Refresh(editing.Id, keepDraft: true);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized || syncing) return;
        Refresh(editing?.Id, preferences || Draft != before);
    }

    private void ClearClick(object sender, RoutedEventArgs e) { Search.Clear(); Search.Focus(); }
    private void AddClick(object sender, RoutedEventArgs e) => NewEntry();
    private void MoveUpClick(object sender, RoutedEventArgs e) => Move(-1);
    private void MoveDownClick(object sender, RoutedEventArgs e) => Move(1);
    private void SaveClick(object sender, RoutedEventArgs e) => Save();
    private void SaveSettings(object sender, RoutedEventArgs e) => ApplySettings();
    private void ExitClick(object sender, RoutedEventArgs e) => RequestExit();
    private void PreferencesClick(object sender, RoutedEventArgs e) => ShowPreferences();

    private void CancelClick(object sender, RoutedEventArgs e)
    {
        if (preferences || CanLeave()) Back();
    }

    private void Back()
    {
        preferences = false;
        Refresh(editing?.Id);
    }

    private Popup? folders;
    internal FolderPicker? VisiblePicker => folders?.IsOpen == true ? folders.Child as FolderPicker : null;
    private void CloseFolders()
    {
        if (folders != null) folders.IsOpen = false;
    }

    private void FilterClick(object sender, RoutedEventArgs e) => ShowFolders(true);
    private void PickGroup(object sender, RoutedEventArgs e) => ShowFolders(false);

    private void ShowFolders(bool filter)
    {
        CloseFolders();
        var anchor = filter ? (FrameworkElement)GroupCaption : GroupField;
        var picker = new FolderPicker(library, filter ? group : GroupField.Text.Trim(), filter && pinned, filter)
            { Width = filter ? 262 : Math.Max(240, GroupField.ActualWidth) };
        var popup = new Popup
        {
            PlacementTarget = anchor, Placement = PlacementMode.Bottom, VerticalOffset = 5,
            AllowsTransparency = true, StaysOpen = false, PopupAnimation = PopupAnimation.Fade, Child = picker
        };
        folders = popup;
        popup.Closed += (_, _) => { if (folders == popup) folders = null; };
        picker.Close = () => { popup.IsOpen = false; if (filter) FilterButton.Focus(); else GroupField.Focus(); };
        picker.Create = text =>
        {
            popup.IsOpen = false;
            GroupField.Text = text.Length <= CBSharp.Clip.GroupLimit ? text : "";
            GroupField.Focus();
            GroupField.SelectAll();
        };
        picker.SelectedFolder = selected =>
        {
            popup.IsOpen = false;
            if (filter)
            {
                if (!CanLeave()) return;
                group = selected.Folder;
                pinned = selected.Pinned;
                preferences = false;
                Refresh();
            }
            else
            {
                GroupField.Text = selected.Folder ?? "";
                GroupField.Focus();
                GroupField.CaretIndex = GroupField.Text.Length;
            }
        };
        popup.Opened += (_, _) => picker.FocusList();
        popup.IsOpen = true;
    }

    private void ReadClipboard(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = Clipboard.GetText(TextDataFormat.UnicodeText);
            if (string.IsNullOrEmpty(text)) { Report(Ui.T("В буфере обмена нет текста.", "The clipboard contains no text.")); return; }
            if (BodyField.Text.Length > 0 && !Confirm(Ui.T("Заменить текст содержимым буфера Windows?", "Replace the text with the Windows clipboard contents?"), Ui.T("Заменить", "Replace"))) return;
            BodyField.Text = text;
            BodyField.Focus();
            BodyField.CaretIndex = text.Length;
        }
        catch (ExternalException) { Report(Ui.T("Буфер недоступен. Повторите попытку.", "Clipboard unavailable. Try again.")); }
    }

    internal void ShowPreferences()
    {
        if (!CanLeave()) return;
        LeaveAppearance();
        if (Draft != before) LoadItem(editing);
        Dismiss();
        preferences = true;
        EditView.Visibility = Visibility.Collapsed;
        Preferences.Visibility = Visibility.Visible;
        Entries.SelectedIndex = -1;
        UpdateArrows();
        proposed = library.Shortcut;
        Retention.Set(library.SecretLifetimeSeconds);
        Session.Set(library.VaultSessionSeconds);
        KeyField.Text = proposed.ToString();
        StartupField.IsChecked = Startup.Enabled;
        UpdatesField.IsChecked = library.CheckUpdates;
        DirectField.IsChecked = library.DirectInput;
        ExcludeField.IsChecked = library.ExcludeFromHistory;
        MarkExamples();
        RefreshShortcut();
        KeyField.Focus();
    }

    private void RecordShortcut(Key key, ModifierKeys mods)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
        var candidate = new Shortcut(mods, key);
        if (!candidate.IsValid)
        {
            KeyHint.Text = candidate.IsReserved ? Ui.T("Сочетание занято редактированием или навигацией.", "This shortcut is reserved for editing or navigation.")
                : Ui.T("Выберите Ctrl или Alt и букву, цифру, пробел либо клавишу от F1 до F11.", "Use Ctrl or Alt with a letter, digit, Space or F1–F11.");
            return;
        }
        proposed = candidate;
        KeyField.Text = proposed.ToString();
        KeyHint.Text = Ui.T("Нажмите «Сохранить», чтобы применить новое сочетание.", "Select Save to apply the new shortcut.");
        Dismiss();
    }

    private void DefaultClick(object sender, RoutedEventArgs e) =>
        RecordShortcut(Shortcut.Default.Key, Shortcut.Default.Modifiers);

    private void ApplySettings()
    {
        if (!Retention.TryRead(out long seconds)) { Report((string)FindResource("Ui.InvalidTime")); return; }
        if (!Session.TryRead(out long session) || session == 0) { Report(Ui.T("Укажите длительность сеанса от 1 секунды.", "Enter a session duration of at least one second.")); return; }
        var candidate = library with { Shortcut = proposed, SecretLifetimeSeconds = seconds, VaultSessionSeconds = session, ExcludeFromHistory = ExcludeField.IsChecked == true,
            DirectInput = DirectField.IsChecked == true, CheckUpdates = UpdatesField.IsChecked == true };
        bool tried = false;
        if (Hotkey?.TryChange(proposed, () => { tried = true; return Commit(candidate); }) != true)
        {
            if (!tried) Report(Ui.T("Это сочетание недоступно. Выберите другую горячую клавишу.", "That shortcut is unavailable. Choose a different one."));
            return;
        }
        SessionChanged?.Invoke(session);
        HotkeyChanged?.Invoke();
        bool startup = Startup.Set(StartupField.IsChecked == true);
        Back();
        if (!startup) Report(Ui.T("Настройки сохранены, но автозапуск изменить не удалось. Проверьте, не запрещает ли это антивирус, и длину пути к CB#.",
            "Settings saved, but startup could not be changed. Check your antivirus and the length of the path to CB#."));
    }

    private void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Ui.T("Импорт записей CB#", "Import CB# entries"), Filter = Ui.T("Библиотека CB#|*.json;*.bak|Все файлы|*.*", "CB# library|*.json;*.bak|All files|*.*") };
        dialogs++;
        try
        {
            if (dialog.ShowDialog(this) != true) return;
            var merged = library.Merge(Samples.Localize(LibraryStore.Read(dialog.FileName), library.Language));
            int added = merged.Items.Count - library.Items.Count;
            if (added == 0) { Report(Ui.T("Все записи уже есть в библиотеке.", "All entries are already in your library.")); return; }
            if (Confirm(Ui.T($"Добавить записи в библиотеку ({added})?", $"Add these entries to your library ({added})?"), Ui.T("Добавить", "Add")) && Commit(merged))
            {
                Refresh(keepDraft: true);
                Report(Ui.T($"Добавлено записей — {added}.", $"Added {added} entries."));
            }
        }
        catch (Exception ex) when (LibraryStore.IsFileError(ex)) { Report(Ui.T("Не удалось прочитать файл библиотеки.", "Could not read the library file.")); }
        finally { dialogs--; }
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = Ui.T("Экспорт без шифрования", "Export unencrypted library"), Filter = Ui.T("Библиотека CB#|*.json", "CB# library|*.json"),
            FileName = $"CBSharp-{DateTime.Today:yyyy-MM-dd}.json", DefaultExt = ".json", OverwritePrompt = true };
        dialogs++;
        try
        {
            if (dialog.ShowDialog(this) != true) return;
            store.Export(dialog.FileName, library);
            Report(Ui.T("Библиотека экспортирована.", "Library exported."));
        }
        catch (Exception ex) when (LibraryStore.IsFileError(ex)) { Report(Ui.T("Не удалось экспортировать библиотеку.", "Could not export the library.")); }
        finally { dialogs--; }
    }

    private void ExamplesClick(object sender, RoutedEventArgs e)
    {
        if (!Confirm(Ui.T("Удалить все неизменённые примеры? Ваши записи останутся.", "Remove all unchanged examples? Your entries will be kept."), Ui.T("Удалить", "Remove"))) return;
        if (Remove(item => item.Example))
        {
            MarkExamples();
            Refresh(keepDraft: true);
            Report(Ui.T("Примеры удалены.", "Examples removed."), true);
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys mods = Keyboard.Modifiers;
        if (key == Key.F1 && mods == ModifierKeys.None)
        {
            HelpRequested?.Invoke();
            e.Handled = true;
            return;
        }
        if (Styling)
        {
            if (key == Key.Escape) { LeaveAppearance(); e.Handled = true; }
            return;
        }
        if (key == Key.Down && GroupField.IsKeyboardFocused && mods is ModifierKeys.None or ModifierKeys.Alt)
        {
            ShowFolders(false);
            e.Handled = true;
            return;
        }
        if (key == Key.Escape)
        {
            if (preferences) Back();
            else if (Search.IsKeyboardFocused && Search.Text.Length > 0) Search.Clear();
            else Hide();
        }
        else if (mods == ModifierKeys.Control && key is Key.S or Key.Enter) Save();
        else if (preferences && KeyField.IsKeyboardFocused && key != Key.Tab) RecordShortcut(key, mods);
        else if (key == Key.N && mods == ModifierKeys.Control) NewEntry();
        else if (key == Key.Z && mods == ModifierKeys.Control && removed.Count > 0 && Keyboard.FocusedElement is not TextBox) Undo();
        else if (key == Key.F && mods == ModifierKeys.Control) { Search.Focus(); Search.SelectAll(); }
        else if (key == Key.OemComma && mods == ModifierKeys.Control) ShowPreferences();
        else if (key is Key.Up or Key.Down && mods == ModifierKeys.Alt) Move(key == Key.Up ? -1 : 1);
        else if (key == Key.F2 && !preferences) { NameField.Focus(); NameField.SelectAll(); }
        else if (key == Key.F3 && !e.IsRepeat) ChangeLayout(MenuModel.NextLayout(library.Layout));
        else return;
        e.Handled = true;
    }
}
