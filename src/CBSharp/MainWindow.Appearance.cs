using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CBSharp;

public partial class MainWindow
{
    private readonly Wheel sample = new() { Focusable = false };
    private bool Styling => AppearanceView.Visibility == Visibility.Visible;

    private void InitAppearance()
    {
        Canvas.SetLeft(sample, -105);
        Canvas.SetTop(sample, -105);
        PreviewCanvas.Children.Add(sample);
        DrawChips(HeaderChips, ColorSet.Get(library.Palette, library.Custom));
    }

    internal static void DrawChips(StackPanel parent, ColorSet scheme)
    {
        parent.Children.Clear();
        foreach (var color in scheme.Colors.Take(3))
            parent.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = color, Margin = new Thickness(0,0,2,0),
                Stroke = new SolidColorBrush(Color.FromArgb(38,255,255,255)), StrokeThickness = .8 });
    }

    internal void ShowAppearance()
    {
        Dismiss();
        EditView.Visibility = Preferences.Visibility = Visibility.Collapsed;
        AppearanceView.Visibility = Visibility.Visible;
        AppearanceToggle.Background = (Brush)FindResource("Line");
        DrawChoices();
    }

    private void LeaveAppearance()
    {
        if (!Styling) return;
        AppearanceView.Visibility = Visibility.Collapsed;
        AppearanceToggle.ClearValue(BackgroundProperty);
        EditView.Visibility = preferences ? Visibility.Collapsed : Visibility.Visible;
        Preferences.Visibility = preferences ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AppearanceClick(object sender, RoutedEventArgs e)
    {
        if (Styling) LeaveAppearance();
        else ShowAppearance();
    }

    private void DrawChoices()
    {
        PaletteChoices.Children.Clear();
        var choices = ColorSet.All.AsEnumerable();
        if (library.Custom != null) choices = choices.Append(ColorSet.Get(Palette.Custom, library.Custom));
        foreach (var colors in choices)
        {
            bool selected = colors.Key == library.Palette;
            var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DrawChips(chips, colors);
            var row = new DockPanel();
            row.Children.Add(chips);
            if (selected)
            {
                var check = new TextBlock { Text = "\uE73E", FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Accent") };
                DockPanel.SetDock(check, Dock.Right);
                row.Children.Add(check);
            }
            row.Children.Add(new TextBlock { Text = colors.Name, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(9,0,0,0), FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal });
            var button = new Button { Style = (Style)FindResource("FlyoutButton"), Content = row,
                Tag = colors.Key, Height = library.Custom == null ? 36 : 32, Margin = new Thickness(0,1,0,1) };
            System.Windows.Automation.AutomationProperties.SetName(button, colors.Name);
            if (selected) button.Background = new SolidColorBrush(Color.FromRgb(58,50,80));
            button.MouseEnter += (_, _) => PreviewPalette(colors.Key);
            button.MouseLeave += (_, _) => PreviewPalette(library.Palette);
            button.Click += (_, _) => ChangePalette(colors.Key);
            PaletteChoices.Children.Add(button);
        }
        Mark(OnestFont, library.Font == DialFont.Onest);
        Mark(SystemFont, library.Font == DialFont.System);
        Mark(MonoFont, library.Font == DialFont.Mono);
        Mark(RussianMode, library.Language == UiLanguage.Russian);
        Mark(EnglishMode, library.Language == UiLanguage.English);
        PreviewPalette(library.Palette);
    }

    private static void Mark(Button button, bool selected) => button.Tag = selected ? "selected" : null;

    private void PreviewPalette(Palette palette)
    {
        if (!Styling) return;
        sample.Reset(Samples.Create(library.Language) with { Palette = palette, Custom = library.Custom, Font = library.Font });
        sample.Select(0);
    }

    private void EditColorsClick(object sender, RoutedEventArgs e)
    {
        if (dialogs != 0) return;
        dialogs++;
        try
        {
            var picker = new PaletteWindow(this, library);
            if (picker.ShowDialog() == true) ChangePalette(Palette.Custom, picker.Draft);
        }
        finally { dialogs--; }
    }

    internal void ChangePalette(Palette palette, CustomPalette? draft = null)
    {
        var colors = draft ?? library.Custom;
        if (palette == library.Palette && colors == library.Custom) return;
        if (!Commit(library with { Palette = palette, Custom = colors })) return;
        DrawChips(HeaderChips, ColorSet.Get(palette, colors));
        if (Styling) DrawChoices();
        HotkeyChanged?.Invoke();
    }

    private void FontClick(object sender, RoutedEventArgs e)
    {
        var font = sender == OnestFont ? DialFont.Onest : sender == MonoFont ? DialFont.Mono : DialFont.System;
        if (font != library.Font && Commit(library with { Font = font })) DrawChoices();
    }

    private void ToggleLanguage(object sender, RoutedEventArgs e) =>
        ChangeLanguage(library.Language == UiLanguage.English ? UiLanguage.Russian : UiLanguage.English);

    private void LanguageClick(object sender, RoutedEventArgs e) =>
        ChangeLanguage(sender == EnglishMode ? UiLanguage.English : UiLanguage.Russian);

    internal void ChangeLanguage(UiLanguage language)
    {
        var styling = Styling;
        if (library.Language == language || !Commit(Samples.Localize(library, language))) return;
        Dismiss();
        Ui.Apply(language);
        Refresh(editing?.Id, preferences || Draft != before);
        if (styling) ShowAppearance();
        HotkeyChanged?.Invoke();
    }
}
