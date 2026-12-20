using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CBSharp;

internal partial class FolderPicker : UserControl
{
    internal sealed record Option(string Label, string? Folder, bool Pinned, string Icon, Brush Color, int Count, bool Active)
    {
        public string Check => Active ? "\uE73E" : "";
        public Visibility FolderVisible => Folder == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private readonly List<Option> entries = [];
    internal Action<Option>? SelectedFolder { get; set; }
    internal Action<string>? Create { get; set; }
    internal Action? Close { get; set; }

    internal FolderPicker(Library data, string? current, bool pinned, bool filter)
    {
        InitializeComponent();
        var counts = data.Items.GroupBy(x => x.Group, Library.Comparer).ToDictionary(x => x.Key, x => x.Count(), Library.Comparer);
        Brush accent = (Brush)FindResource("Accent");
        if (filter)
        {
            entries.Add(new(Ui.T("Все записи", "All entries"), null, false, "\uE8FD", accent, data.Items.Count, current == null && !pinned));
            entries.Add(new(Ui.T("Закреплённые", "Pinned"), null, true, "\uE718", accent, data.Items.Count(x => x.Pinned), pinned));
        }
        var palette = ColorSet.Get(data.Palette == Palette.Paper ? Palette.Iris : data.Palette, data.Custom);
        int index = 0;
        foreach (var name in data.Groups())
            entries.Add(new(name, name, false, "", palette.Colors[data.FolderColor(index++)], counts[name], !pinned && Library.Comparer.Equals(current, name)));
        CreateRow.Visibility = filter ? Visibility.Collapsed : Visibility.Visible;
        FindBox.Visibility = entries.Count > 6 ? Visibility.Visible : Visibility.Collapsed;
        Fill();
    }

    internal void FocusList()
    {
        if (FindBox.Visibility == Visibility.Visible) Find.Focus();
        else if (Options.SelectedIndex >= 0)
        {
            Options.ScrollIntoView(Options.SelectedItem);
            Options.UpdateLayout();
            (Options.ItemContainerGenerator.ContainerFromIndex(Options.SelectedIndex) as ListBoxItem)?.Focus();
        }
        else Options.Focus();
    }

    private void Fill()
    {
        var filtered = entries.Where(x => x.Label.Contains(Find.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        Options.ItemsSource = filtered;
        Options.SelectedItem = filtered.FirstOrDefault(x => x.Active) ?? filtered.FirstOrDefault();
        NoMatches.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FindHint.Visibility = Find.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FindChanged(object sender, TextChangedEventArgs e) { if (IsInitialized) Fill(); }
    private void AddClick(object sender, RoutedEventArgs e) => Create?.Invoke(Find.Text.Trim());
    private void OptionClick(object sender, MouseButtonEventArgs e)
    {
        if (((ListBoxItem)sender).DataContext is Option item) { e.Handled = true; SelectedFolder?.Invoke(item); }
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close?.Invoke(); }
        else if (e.Key == Key.Enter && !e.IsRepeat && (Options.IsKeyboardFocusWithin || Find.IsKeyboardFocused))
        {
            e.Handled = true;
            if (Options.SelectedItem is Option item) SelectedFolder?.Invoke(item);
            else if (CreateRow.IsVisible) Create?.Invoke(Find.Text.Trim());
        }
        else if (Find.IsKeyboardFocused && e.Key is Key.Up or Key.Down && Options.Items.Count > 0)
        {
            Options.SelectedIndex = Math.Clamp(Options.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Options.Items.Count - 1);
            Options.ScrollIntoView(Options.SelectedItem);
            e.Handled = true;
        }
    }
}
