using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using static CBSharp.MenuModel;

namespace CBSharp;

// The pictures are drawn by the same controls the program uses, so they always match it.
// They contain only the built-in examples, never the user's entries.
internal partial class HelpWindow
{
    private const double StageWidth = 678, StageHeight = 378;

    private Library Example(MenuLayout layout = MenuLayout.Folders) => Samples.Create(shown.Language) with
    {
        Layout = layout, Palette = shown.Palette, Custom = shown.Custom, Font = shown.Font
    };

    private static Canvas Stage() => new() { Width = StageWidth, Height = StageHeight, ClipToBounds = true, IsHitTestVisible = false };

    private static T Put<T>(Canvas stage, T item, double x, double y) where T : UIElement
    {
        Canvas.SetLeft(item, x);
        Canvas.SetTop(item, y);
        stage.Children.Add(item);
        return item;
    }

    // The point is the center of the circle, or the center of the map.
    private static Wheel PutWheel(Canvas stage, Library library, double x, double y, double scale, string query = "")
    {
        var wheel = new Wheel { ToolsEnabled = true, Focusable = false, LayoutTransform = new ScaleTransform(scale, scale) };
        wheel.Reset(library, query);
        return Put(stage, wheel, x - wheel.Width * scale / 2, y - wheel.Height * scale / 2);
    }

    private static Point On(double x, double y, double scale, Point spot) => new(x + (spot.X - Wheel.Center) * scale, y + (spot.Y - Wheel.Center) * scale);

    private static void PutPanel(Canvas stage, UserControl panel, double x, double y, double scale)
    {
        panel.LayoutTransform = new ScaleTransform(scale, scale);
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.None);
        Put(stage, panel, x, y);
    }

    private static void PutPointer(Canvas stage, Point at) => Put(stage, new Path
    {
        Data = Geometry.Parse("M0,0 L0,19 L4.4,15 L7.4,21.8 L10.4,20.5 L7.5,13.9 L13.4,13.4 Z"),
        Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round
    }, at.X, at.Y);

    private static Border Badge(int number) => new()
    {
        Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = (Brush)Application.Current.FindResource("Accent"),
        Child = new TextBlock { Text = number.ToString(), FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x21, 0x17, 0x37)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
    };

    private static void PutBadge(Canvas stage, int number, double x, double y)
    {
        var badge = Badge(number);
        badge.Width = badge.Height = 26;
        badge.CornerRadius = new CornerRadius(13);
        badge.BorderThickness = new Thickness(2);
        badge.BorderBrush = new SolidColorBrush(Color.FromRgb(0x17, 0x17, 0x1C));
        Put(stage, badge, x - 13, y - 13);
    }

    private static StackPanel Keys(params string[] names)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (string name in names)
        {
            if (name == "+") { row.Children.Add(Words("+", 15, true)); continue; }
            row.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x33, 0x32, 0x3E)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x5C, 0x59, 0x6C)),
                BorderThickness = new Thickness(1, 1, 1, 3), CornerRadius = new CornerRadius(6), MinWidth = 34, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }
            });
        }
        return row;
    }

    private string[] ShortcutKeys => string.Join(" + ", Key.ToString().Split(" + ")).Split(' ');

    private static TextBlock Words(string text, double size, bool quiet = false, double width = double.NaN) => new()
    {
        Text = text, FontSize = size, Width = width, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        Margin = text == "+" ? new Thickness(0, 0, 6, 0) : default,
        Foreground = (Brush)Application.Current.FindResource(quiet ? "Mute" : "Ink")
    };

    // A text field of some other program.
    private static Border Field(string text, double width, bool selected, bool caret = false)
    {
        var words = new TextBlock { Text = text, FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x28)), VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(2, 1, 2, 1) };
        if (selected) words.Background = new SolidColorBrush(Color.FromRgb(0xA9, 0xCB, 0xFF));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { words } };
        if (caret) row.Children.Add(new Rectangle { Width = 1.5, Height = 19, Fill = Brushes.Black });
        return new Border { Width = width, Height = 42, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF8)), Padding = new Thickness(10, 0, 10, 0), Child = row };
    }

    private UIElement DrawWelcome()
    {
        var stage = Stage();
        const double x = 168, y = 236, scale = .76;
        PutBadge(stage, 1, 34, 45);
        Put(stage, Keys(ShortcutKeys), 56, 28);
        var wheel = PutWheel(stage, Example(MenuLayout.Direct), x, y, scale);
        wheel.Select(1);
        var spot = On(x, y, scale, Wheel.Polar(wheel.RootAngle(1), 111));
        PutPointer(stage, new Point(spot.X + 12, spot.Y + 14));
        PutBadge(stage, 2, spot.X + 34, spot.Y - 30);
        PutTray(stage, 372, true);
        PutBadge(stage, 3, 392, 271);
        PutPointer(stage, new Point(520, 274));
        return stage;
    }

    // The real menu, taken out of a window that is never shown.
    private void PutTray(Canvas stage, double x, bool help)
    {
        var source = new TrayPanel(editor);
        if (help) source.HelpItem.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x3F, 0x6B));
        var menu = (FrameworkElement)source.Content;
        source.Content = null;
        source.Close();
        KeyboardNavigation.SetTabNavigation(menu, KeyboardNavigationMode.None);
        menu.Width = 302;
        var host = new Viewbox { Width = 224, Child = new ContentControl { Content = menu, FontSize = 13, Focusable = false } };
        Canvas.SetBottom(host, 50);
        Canvas.SetLeft(host, x + 18);
        stage.Children.Add(host);
        Put(stage, new Border { Width = 290, Height = 40, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x36)) }, x, 332);
        Put(stage, new TextBlock { Text = "\uE70E", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, Foreground = (Brush)FindResource("Mute") }, x + 172, 347);
        Put(stage, new Image { Width = 22, Height = 22, Source = (ImageSource)new ImageSourceConverter().ConvertFromString("pack://application:,,,/CBSharp;component/Assets/Mark.png")! }, x + 200, 341);
        Put(stage, Words("12:30", 13), x + 242, 343);
    }

    private UIElement DrawInsert()
    {
        var stage = Stage();
        const double x = 450, y = 146, scale = .8;
        var wheel = PutWheel(stage, Example(), x, y, scale);
        wheel.Expand(1);
        wheel.Select(Leaf(1, 0));
        PutBadge(stage, 1, 34, 62);
        Put(stage, Keys(ShortcutKeys), 56, 45);
        Put(stage, Words(Ui.T("в поле ввода", "in a text field"), 13, true), 57, 86);
        Put(stage, Words(Ui.T("Результат:", "Result:"), 13, true), 24, 252);
        Put(stage, Field(wheel.Item(Leaf(1, 0))!.Body, 208, false, true), 24, 276);
        var folder = On(x, y, scale, Wheel.Polar(wheel.RootAngle(1) + 36, 138));
        var leaf = On(x, y, scale, Wheel.Polar(wheel.ChildAngle(0), 226));
        PutBadge(stage, 2, folder.X, folder.Y);
        PutBadge(stage, 3, leaf.X + 38, leaf.Y - 34);
        PutPointer(stage, new Point(leaf.X + 14, leaf.Y + 20));
        return stage;
    }

    private UIElement DrawSave()
    {
        var stage = Stage();
        const double x = 176, y = 232, scale = .8;
        PutBadge(stage, 1, 28, 31);
        Put(stage, Field(Ui.T("Перезвоню после обеда", "I will call you after lunch"), 262, true), 48, 10);
        var wheel = PutWheel(stage, Example(), x, y, scale);
        wheel.Selected = true;
        wheel.Replacing = true;
        wheel.Select(CaptureSelection);
        var plus = On(x, y, scale, new Point(Wheel.Center - 30, Wheel.Center - 10));
        PutPointer(stage, new Point(plus.X + 2, plus.Y + 2));
        PutBadge(stage, 2, plus.X - 20, plus.Y - 20);
        PutPanel(stage, new QuickSave(Example(), Ui.T("Перезвоню после обеда", "I will call you after lunch"), _ => null), 346, 24, .85);
        PutBadge(stage, 3, 356, 206);
        return stage;
    }

    private UIElement DrawReplace()
    {
        var stage = Stage();
        const double x = 138, y = 172, scale = .73;
        var library = Example();
        var wheel = PutWheel(stage, library, x, y, scale);
        wheel.Selected = true;
        wheel.Replacing = true;
        wheel.Expand(1);
        wheel.Select(Leaf(1, 0));
        var leaf = On(x, y, scale, Wheel.Polar(wheel.ChildAngle(0), 226));
        PutPointer(stage, new Point(leaf.X + 10, leaf.Y + 16));
        PutBadge(stage, 2, leaf.X + 30, leaf.Y - 34);
        Put(stage, Keys("Ctrl"), leaf.X - 6, leaf.Y - 88);
        PutPanel(stage, new QuickEdit(wheel.Item(Leaf(1, 0))!, _ => null, null, Ui.T("Здравствуйте!", "Good afternoon!"), QuickEdit.FilledNote, true), 366, 68, .75);
        PutBadge(stage, 1, 376, 33);
        Put(stage, Field(Ui.T("Здравствуйте!", "Good afternoon!"), 246, true), 396, 12);
        PutBadge(stage, 3, 630, 336);
        return stage;
    }

    private UIElement DrawSearch()
    {
        var stage = Stage();
        string typed = Ui.T("при", "gre"), swapped = Ui.T("ghb", "пку");
        PutBadge(stage, 1, 34, 103);
        Put(stage, Keys(typed.ToUpperInvariant().Select(c => c.ToString()).ToArray()), 56, 86);
        Put(stage, Words(Ui.T("или в другой раскладке", "or with the other keyboard layout"), 13, true), 57, 134);
        Put(stage, Keys(swapped.ToUpperInvariant().Select(c => c.ToString()).ToArray()), 56, 160);
        PutBadge(stage, 3, 34, 257);
        Put(stage, Keys("Enter"), 56, 240);
        var wheel = PutWheel(stage, Example(), 470, 189, .98, typed);
        wheel.Select(0);
        PutBadge(stage, 2, 365, 74);
        return stage;
    }

    private UIElement DrawLayouts()
    {
        var stage = Stage();
        void Name(string text, double center) => Put(stage, new TextBlock { Text = text, Width = 200, TextAlignment = TextAlignment.Center, FontSize = 14, FontWeight = FontWeights.SemiBold }, center - 100, 298);
        PutWheel(stage, Example(), 106, 184, .56);
        Name(Ui.T("Папки", "Folders"), 106);
        PutWheel(stage, Example(MenuLayout.Direct), 306, 184, .56);
        Name(Ui.T("Записи", "Entries"), 306);
        PutWheel(stage, Example(MenuLayout.Map), 541, 184, .4);
        Name(Ui.T("Карта", "Map"), 541);
        var keys = Put(stage, Keys("F3"), 0, 24);
        Canvas.SetLeft(keys, 320);
        PutBadge(stage, 1, 304, 41);
        return stage;
    }

    private UIElement DrawSafe()
    {
        var stage = Stage();
        const double x = 168, y = 189, scale = .88;
        var wheel = PutWheel(stage, Example(), x, y, scale);
        wheel.Select(Safe);
        var spot = On(x, y, scale, new Point(Wheel.Center + 30, Wheel.Center - 10));
        PutPointer(stage, new Point(spot.X + 3, spot.Y + 3));
        PutBadge(stage, 1, spot.X + 18, spot.Y - 20);

        var rows = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(2, 0, 2, 12) };
        head.Children.Add(Symbol("\uE72E", 17));
        var time = Words("02:00", 13, true);
        DockPanel.SetDock(time, Dock.Right);
        head.Children.Add(time);
        head.Children.Add(new TextBlock { Text = "Pass Safe", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(11, 0, 0, 0) });
        rows.Children.Add(head);
        rows.Children.Add(new Border { Height = 38, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x1C)), Margin = new Thickness(0, 0, 0, 12),
            Child = new TextBlock { Text = "PIN   ● ● ● ● ● ●", FontSize = 13, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } });
        foreach (string name in new[] { Ui.T("Почта", "Mail"), Ui.T("Рабочий портал", "Work portal"), Ui.T("Домашний Wi-Fi", "Home Wi-Fi") })
        {
            var row = new DockPanel();
            row.Children.Add(Symbol("\uE8D7", 14));
            var hidden = Words("●●●●●●●●", 9, true);
            DockPanel.SetDock(hidden, Dock.Right);
            row.Children.Add(hidden);
            row.Children.Add(new TextBlock { Text = name, FontSize = 14, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            rows.Children.Add(new Border { Height = 42, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 0, 4), Child = row,
                Background = rows.Children.Count == 2 ? new SolidColorBrush(Color.FromRgb(0x37, 0x33, 0x46)) : Brushes.Transparent });
        }
        Put(stage, new Border { Width = 306, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromRgb(0x23, 0x23, 0x2B)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x51, 0x4E, 0x60)), BorderThickness = new Thickness(1), Padding = new Thickness(16, 15, 16, 12), Child = rows }, 350, 62);
        PutBadge(stage, 2, 350, 131);
        PutBadge(stage, 3, 350, 183);
        PutPointer(stage, new Point(520, 192));
        return stage;
    }

    private static TextBlock Symbol(string glyph, double size) => new()
    {
        Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)Application.Current.FindResource("Accent")
    };

    private UIElement DrawTray()
    {
        var stage = Stage();
        PutTray(stage, 16, false);
        PutPointer(stage, new Point(230, 354));
        PutBadge(stage, 1, 208, 336);
        PutBadge(stage, 2, 36, 32);

        var table = new StackPanel();
        foreach (var (keys, meaning) in new (string[], string)[]
        {
            (ShortcutKeys, Ui.T("открыть круг", "open the wheel")),
            (["Ctrl", "+", "S"], Ui.T("сохранить выделенное", "save the selection")),
            (["F3"], Ui.T("сменить вид круга", "change the layout")),
            (["F2"], Ui.T("открыть редактор", "open the editor")),
            (["Ctrl", "+", "N"], Ui.T("новая запись", "new entry")),
            (["F1"], Ui.T("эта инструкция", "this guide"))
        })
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 13) };
            var left = Keys(keys);
            left.MinWidth = 136;
            row.Children.Add(left);
            row.Children.Add(Words(meaning, 14));
            table.Children.Add(row);
        }
        Put(stage, new Viewbox { MaxWidth = 320, StretchDirection = StretchDirection.DownOnly, Child = table }, 342, 42);
        return stage;
    }
}
