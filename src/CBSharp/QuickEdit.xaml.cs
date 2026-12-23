using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CBSharp;

// Changes a saved entry beside the wheel. Nothing is stored until the user selects Save.
internal partial class QuickEdit : UserControl
{
    internal enum Choice { Saved, Cancel, Close }
    internal event Action<Choice>? Finished;
    internal static string FilledNote => Ui.T("Подставлен выделенный текст. Прежний заменится после сохранения.", "Filled with the selected text. The old text is replaced when you save.");
    internal Clip Item { get; }
    private readonly Func<Clip, string?> save;
    private readonly bool ready;
    private bool named, naming; // named: the title no longer follows the first line of the text.
    internal bool Filled { get; private set; } // Holds the text selected in another app.
    internal bool Changed => TitleField.Text != Item.Title || BodyField.Text != Item.Body;

    internal QuickEdit(Clip item, Func<Clip, string?> save, string? title, string? body, string? note, bool filled = false)
    {
        Item = item;
        this.save = save;
        Filled = filled;
        // A replaced sample would keep a name that no longer describes it.
        named = title != null || (item.Title != CBSharp.Clip.SuggestTitle(item.Body) && !(filled && Samples.IsSampleTitle(item.Title)));
        InitializeComponent();
        ready = true;
        naming = true;
        TitleField.Text = title ?? item.Title;
        naming = false;
        BodyField.Text = body ?? item.Body;
        ShowRename();
        if (note == null) return;
        Note.Text = filled && RenameButton.Visibility == Visibility.Visible
            ? note + Ui.T(" Название останется прежним.", " The title stays the same.") : note;
        Note.Visibility = RevertButton.Visibility = Visibility.Visible;
    }

    internal void Begin()
    {
        // The new text is already in place, so Enter is enough to save it.
        if (Filled) { SaveButton.Focus(); return; }
        BodyField.Focus();
        BodyField.SelectAll();
    }

    private void Revert(object sender, RoutedEventArgs e)
    {
        Filled = false;
        naming = true;
        TitleField.Text = Item.Title;
        naming = false;
        named = Item.Title != CBSharp.Clip.SuggestTitle(Item.Body);
        BodyField.Text = Item.Body;
        Note.Visibility = RevertButton.Visibility = Visibility.Collapsed;
        Begin();
    }

    private void TitleChanged(object sender, TextChangedEventArgs e)
    {
        if (!ready) return;
        if (!naming) named = true;
        ShowRename();
    }

    private void ShowRename() => RenameButton.Visibility =
        string.IsNullOrWhiteSpace(BodyField.Text) || TitleField.Text == CBSharp.Clip.SuggestTitle(BodyField.Text) ? Visibility.Collapsed : Visibility.Visible;

    private void Rename(object sender, RoutedEventArgs e)
    {
        naming = true;
        TitleField.Text = CBSharp.Clip.SuggestTitle(BodyField.Text);
        naming = false;
        named = false;
        if (Filled) Note.Visibility = Visibility.Collapsed;
        SaveButton.Focus();
    }

    private void BodyChanged(object sender, TextChangedEventArgs e)
    {
        if (!ready) return;
        Warning.Visibility = Visibility.Collapsed;
        if (named) { ShowRename(); return; }
        naming = true;
        TitleField.Text = CBSharp.Clip.SuggestTitle(BodyField.Text);
        naming = false;
    }

    internal void Save()
    {
        string body = BodyField.Text, title = TitleField.Text.Trim();
        if (string.IsNullOrWhiteSpace(body)) { Warn(Ui.T("Введите текст для вставки.", "Enter the text to insert.")); return; }
        if (title.Length == 0) title = CBSharp.Clip.SuggestTitle(body);
        // An edited sample belongs to the user and is no longer translated or removed with the examples.
        if (Changed && save(Item with { Title = title, Body = body, Example = false }) is string error) { Warn(error); return; }
        Finished?.Invoke(Choice.Saved);
    }

    private void Warn(string message) { Warning.Text = message; Warning.Visibility = Visibility.Visible; }
    private void SaveClick(object sender, RoutedEventArgs e) => Save();
    private void Cancel(object sender, RoutedEventArgs e) => Finished?.Invoke(Choice.Cancel);

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Finished?.Invoke(Choice.Close); }
        else if (e.Key is Key.Enter or Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat) Save();
        }
    }
}
