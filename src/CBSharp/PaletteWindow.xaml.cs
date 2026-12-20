using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CBSharp;

internal partial class PaletteWindow : Window
{
    private readonly CustomPalette original;
    private readonly Library demo;
    private readonly Wheel wheel = new() { Focusable = false, Cursor = Cursors.Hand };
    private readonly Button[] swatches;
    private readonly string hintKey;
    private int selected;
    private double hue, saturation, brightness;
    private bool writing;
    internal CustomPalette Draft { get; private set; }

    internal PaletteWindow(MainWindow parent, Library library)
    {
        InitializeComponent();
        if (parent.IsVisible) Owner = parent;
        hintKey = library.Custom != null && library.Palette != Palette.Custom ? "Ui.ReplaceColors" : "Ui.AutoContrast";
        original = Draft = library.Palette == Palette.Custom ? library.Custom! : CustomPalette.From(ColorSet.Get(library.Palette));
        // The preview never exposes saved entries.
        var samples = Samples.Create(library.Language);
        demo = samples with
        {
            Layout = MenuLayout.Direct, Font = library.Font, Palette = Palette.Custom,
            Items = samples.Items.Take(CustomPalette.Count).ToList()
        };
        Canvas.SetLeft(wheel, -105);
        Canvas.SetTop(wheel, -105);
        SampleCanvas.Children.Add(wheel);
        wheel.MouseLeftButtonDown += (_, e) =>
        {
            int hit = wheel.Hit(e.GetPosition(wheel));
            if (hit is >= 0 and < CustomPalette.Count) SelectPart(hit);
            if (hit == MenuModel.Manage) SelectPart(CustomPalette.Center);
        };
        swatches = new Button[CustomPalette.Count + 3];
        for (int i = 0; i < CustomPalette.Count; i++)
        {
            var button = new Button { Style = (Style)FindResource("Chip"), Width = 38, ToolTip = NameOf(i) };
            AutomationProperties.SetName(button, NameOf(i));
            button.Click += PartClick;
            AccentRow.Children.Add(button);
            swatches[i] = button;
        }
        swatches[CustomPalette.Surface] = FaceButton;
        swatches[CustomPalette.Center] = CoreButton;
        swatches[CustomPalette.Outline] = BorderButton;
        ColorPad.SizeChanged += (_, _) => PlaceCursors();
        HuePad.SizeChanged += (_, _) => PlaceCursors();
        SelectPart(0);
    }

    private static string NameOf(int index) => index switch
    {
        CustomPalette.Surface => Ui.T("Секторы", "Sectors"),
        CustomPalette.Center => Ui.T("Центр", "Center"),
        CustomPalette.Outline => Ui.T("Контур", "Outline"),
        _ => Ui.T("Акцент ", "Accent ") + (index + 1)
    };

    private void HeaderDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void PartClick(object sender, RoutedEventArgs e) => SelectPart(Array.IndexOf(swatches, (Button)sender));

    private void SelectPart(int index)
    {
        selected = index;
        CurrentPart.Text = NameOf(index);
        for (int i = 0; i < swatches.Length; i++)
            swatches[i].Tag = i == index ? "selected" : null;
        ReadColor(Draft[index]);
        RefreshDraft();
    }

    private void ReadColor(string hex)
    {
        Color color = (Color)ColorConverter.ConvertFromString(hex);
        double r = color.R / 255d, g = color.G / 255d, b = color.B / 255d;
        brightness = Math.Max(r, Math.Max(g, b));
        double delta = brightness - Math.Min(r, Math.Min(g, b));
        saturation = brightness <= 0 ? 0 : delta / brightness;
        if (delta > 0)
        {
            double phase = brightness == r ? (g - b) / delta :
                brightness == g ? (b - r) / delta + 2 : (r - g) / delta + 4;
            hue = (phase < 0 ? phase + 6 : phase) / 6;
        }
    }

    internal static Color FromHsv(double h, double s, double v)
    {
        byte Channel(int n)
        {
            double k = (n + 6 * h) % 6;
            return (byte)Math.Round(255 * v * (1 - s * Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
        }
        return Color.FromRgb(Channel(5), Channel(3), Channel(1));
    }

    private void PlaceCursors()
    {
        Canvas.SetLeft(Spot, saturation * ColorPad.ActualWidth - Spot.Width / 2);
        Canvas.SetTop(Spot, (1 - brightness) * ColorPad.ActualHeight - Spot.Height / 2);
        Canvas.SetLeft(HueSpot, hue * HuePad.ActualWidth - HueSpot.Width / 2);
    }

    private void RefreshDraft(bool updateField = true)
    {
        if (updateField)
        {
            writing = true;
            Hex.Text = Draft[selected];
            writing = false;
        }
        SetValid(true);
        wheel.Reset(demo with { Custom = Draft });
        if (selected < CustomPalette.Count) wheel.Select(selected);
        var colors = wheel.Scheme;
        for (int i = 0; i < CustomPalette.Count; i++) swatches[i].Background = colors.Colors[i];
        FaceChip.Fill = colors.Face;
        CoreChip.Fill = colors.Core;
        BorderChip.Fill = colors.Border;
        ColorChip.Background = selected switch
        {
            CustomPalette.Surface => colors.Face,
            CustomPalette.Center => colors.Core,
            CustomPalette.Outline => colors.Border,
            _ => colors.Colors[selected]
        };
        Tone.Background = HueDot.Fill = PaletteContrast.Brush(FromHsv(hue, 1, 1));
        PlaceCursors();
        ResetButton.IsEnabled = Enumerable.Range(0, swatches.Length).Any(i => Draft[i] != original[i]);
    }

    private void SetValid(bool valid)
    {
        ApplyButton.IsEnabled = valid;
        if (!valid) ResetButton.IsEnabled = true;
        Hint.SetResourceReference(TextBlock.TextProperty, valid ? hintKey : "Ui.InvalidColor");
        Hint.Foreground = valid ? (Brush)FindResource("Mute") : Brushes.LightSalmon;
        Hex.Foreground = valid ? (Brush)FindResource("Ink") : Brushes.LightSalmon;
    }

    private void HexChanged(object sender, TextChangedEventArgs e)
    {
        if (writing) return;
        string hex = Hex.Text.Trim().ToUpperInvariant();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        if (!CustomPalette.Valid(hex)) { SetValid(false); return; }
        Draft = Draft.Change(selected, hex);
        ReadColor(hex);
        RefreshDraft(updateField: false);
    }

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        var pad = (Grid)sender;
        pad.Focus();
        pad.CaptureMouse();
        Pick(pad, e.GetPosition(pad));
        e.Handled = true;
    }

    private void MoveDrag(object sender, MouseEventArgs e)
    {
        var pad = (Grid)sender;
        if (!pad.IsMouseCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed) { pad.ReleaseMouseCapture(); return; }
        Pick(pad, e.GetPosition(pad));
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        var pad = (Grid)sender;
        if (pad.IsMouseCaptured) pad.ReleaseMouseCapture();
    }

    internal void Pick(Grid pad, Point position)
    {
        if (pad.ActualWidth <= 0 || pad.ActualHeight <= 0) return;
        var x = Math.Clamp(position.X / pad.ActualWidth, 0, 1);
        if (pad == HuePad) hue = x;
        else
        {
            saturation = x;
            brightness = Math.Clamp(1 - position.Y / pad.ActualHeight, 0, 1);
        }
        UpdatePicked();
    }

    private void Adjust(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        var amount = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? .1 : .01;
        if (e.Key is Key.Left or Key.Down) amount = -amount;
        if (sender == HuePad) hue = Math.Clamp(hue + amount, 0, 1);
        else if (e.Key is Key.Left or Key.Right) saturation = Math.Clamp(saturation + amount, 0, 1);
        else brightness = Math.Clamp(brightness + amount, 0, 1);
        UpdatePicked();
        e.Handled = true;
    }

    private void UpdatePicked()
    {
        var next = Draft.Change(selected, CustomPalette.ToHex(FromHsv(hue, saturation, brightness)));
        if (next == Draft && ApplyButton.IsEnabled && HueDot.Fill is SolidColorBrush old && old.Color == FromHsv(hue, 1, 1))
        {
            PlaceCursors();
            return;
        }
        Draft = next;
        RefreshDraft();
    }

    private void ResetClick(object sender, RoutedEventArgs e)
    {
        Draft = original;
        SelectPart(selected);
    }

    private void ApplyClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
