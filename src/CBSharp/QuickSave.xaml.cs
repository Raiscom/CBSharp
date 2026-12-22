using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CBSharp;

internal partial class QuickSave : UserControl
{
    internal enum Choice { Cancel, Saved, Vault, Update }
    internal event Action<Choice>? Finished;
    private readonly Library library;
    private readonly Func<Clip, string?> save;
    private readonly string body;
    private readonly string[] groups;
    private readonly Dictionary<string, int> counts;
    private const int Batch = 40;
    private readonly List<Button> rows = [];
    private Queue<string> waiting = new(); // Folders without a row yet.
    private int index;

    internal QuickSave(Library library, string text, Func<Clip, string?> save)
    {
        this.library = library;
        this.save = save;
        body = text;
        groups = library.Groups().OrderByDescending(name => Library.Comparer.Equals(name, library.RecentFolder)).ToArray();
        counts = library.Items.GroupBy(x => x.Group, Library.Comparer).ToDictionary(g => g.Key, g => g.Count(), Library.Comparer);
        InitializeComponent();
        // The user may still choose Pass Safe. Never mirror a selection into
        // a visible editable field, accessibility label or undo history.
        TitleField.TextChanged += (_, _) => TitleHint.Visibility =
            TitleField.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateButton.Visibility = library.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Fill();
    }

    private void FilterChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized) Fill();
    }

    private void Fill()
    {
        Placeholder.Visibility = Filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Warning.Visibility = Visibility.Collapsed;
        rows.Clear();
        Folders.Children.Clear();
        string query = Filter.Text.Trim();
        var visible = groups.Where(g => g.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(g => Library.Comparer.Equals(g, query)).ThenByDescending(g => g.StartsWith(query, StringComparison.OrdinalIgnoreCase));
        bool create = query.Length > 0 && !counts.ContainsKey(query);
        if (create) AddFolder(query, true);
        waiting = new(visible);
        More();
        if (rows.Count == 0) AddFolder(library.DefaultGroup, true);
        MoveTo(0);
    }

    // Thousands of rows would freeze the window, so they are added while scrolling.
    private void More()
    {
        for (int i = 0; i < Batch && waiting.TryDequeue(out var name); i++) AddFolder(name, false);
    }

    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange > 0 && e.VerticalOffset + 2 * e.ViewportHeight >= e.ExtentHeight) More();
    }

    private void AddFolder(string name, bool create)
    {
        var row = new DockPanel();
        row.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(create ? "M1,8 H15 M8,1 V15" :
                "M1,5 V3 Q1,2 2,2 H6 L8,4 H14 Q15,4 15,5 V13 Q15,14 14,14 H2 Q1,14 1,13 Z M1,6 H15"),
            Stroke = (Brush)FindResource("Accent"), StrokeThickness = 1.25, StrokeLineJoin = PenLineJoin.Round,
            Width = 17, Height = 17, Margin = new Thickness(0,0,10,0), VerticalAlignment = VerticalAlignment.Center
        });
        var hint = new TextBlock { Text = create ? Ui.T("Создать", "Create") : counts[name].ToString(),
            Style = (Style)FindResource("Hint"), FontSize = 12, Margin = new Thickness(8,0,0,0) };
        DockPanel.SetDock(hint, Dock.Right);
        row.Children.Add(hint);
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var button = new Button { Style = (Style)FindResource("FlyoutButton"), Tag = name, Content = row, Focusable = false,
            Margin = new Thickness(0,1,0,1), ToolTip = Ui.T("Сохранить в папку «", "Save to “") + name + Ui.T("»", "”") };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => SaveIn(name);
        rows.Add(button);
        Folders.Children.Add(button);
    }

    private void MoveTo(int next)
    {
        if (next >= rows.Count) More();
        int previous = index;
        index = Math.Clamp(next, 0, rows.Count - 1);
        foreach (int i in new[] { previous, index }.Distinct().Where(i => i < rows.Count))
        {
            rows[i].Background = i == index ? (Brush)FindResource("Line") : Brushes.Transparent;
            var hint = (TextBlock)((DockPanel)rows[i].Content).Children[1];
            string name = (string)rows[i].Tag;
            hint.Text = counts.TryGetValue(name, out int n) ? (i == index ? "Enter  ↵" : n.ToString()) :
                Ui.T("Создать", "Create") + (i == index ? "  ↵" : "");
        }
        rows[index].BringIntoView();
    }

    internal void SaveIn(string group)
    {
        string title = TitleField.Text.Trim();
        if (title.Length == 0) title = CBSharp.Clip.SuggestTitle(body);
        var folder = library.NormalizeGroup(group);
        var item = new Clip(Guid.NewGuid(), title, body, folder, Pinned.IsChecked == true);
        if (library.Items.Any(x => Library.Comparer.Equals(x.Group, folder) && x.Body == body))
        {
            Warn(Ui.T("Этот текст уже есть в папке. Выбери другую.", "Already in this folder. Choose another one."));
            return;
        }
        if (save(item) is string error) { Warn(error); return; }
        Finish(Choice.Saved);
    }

    private void Warn(string message) { Warning.Text = message; Warning.Visibility = Visibility.Visible; }
    private void Finish(Choice choice) => Finished?.Invoke(choice);
    private void Cancel(object sender, RoutedEventArgs e) => Finish(Choice.Cancel);
    private void ToVault(object sender, RoutedEventArgs e) => Finish(Choice.Vault);
    private void Update(object sender, RoutedEventArgs e) => Finish(Choice.Update);
    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Finish(Choice.Cancel); e.Handled = true; }
        else if (e.Key is Key.Up or Key.Down)
        {
            MoveTo(index + (e.Key == Key.Up ? -1 : 1));
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button)
        {
            e.Handled = true;
            if (!e.IsRepeat) SaveIn((string)rows[index].Tag);
        }
    }
}
