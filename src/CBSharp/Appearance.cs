using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace CBSharp;

internal enum UiLanguage { Russian, English }
internal enum Palette { Iris, Sea, Glacier, Apricot, Graphite, Paper, Custom }
internal enum DialFont { Onest, System, Mono }

internal sealed class ColorSet
{
    internal Palette Key { get; }
    private readonly string ru, en;
    public string Name => Ui.T(ru, en);
    public Brush[] Colors { get; }
    internal Brush Text { get; }
    internal Brush Subtle { get; }
    internal Brush Background { get; }
    internal Brush Core { get; }
    internal Brush Face { get; }
    internal Brush Hover { get; }
    internal Brush Border { get; }
    internal Brush[] OnAccent { get; }
    internal Brush[] Marks { get; }
    internal Brush[] OnMark { get; }
    internal Brush[] MapMarks { get; }
    internal Brush[] MapLabels { get; }
    internal Brush CoreText { get; }
    internal Brush CoreSubtle { get; }
    internal Brush HighlightText { get; }
    internal CustomPalette? Source { get; }

    private ColorSet(Palette key, string ru, string en, string background, string core, string face,
        string hover, string border, string[] colors)
    {
        Key = key;
        this.ru = ru;
        this.en = en;
        bool light = key == Palette.Paper;
        Background = Color(background);
        Core = Color(core);
        Face = Color(face);
        Hover = Color(hover);
        Border = Color(border);
        Text = Color(light ? "#22243B" : "#F8F8FC");
        Subtle = Color(light ? "#565B70" : "#B3B7C7");
        Colors = colors.Select(Color).ToArray();
        OnAccent = OnMark = Enumerable.Repeat(Color(light ? "#FFFFFF" : "#14141F"), Colors.Length).ToArray();
        Marks = MapMarks = MapLabels = Colors;
        CoreText = Text;
        CoreSubtle = Subtle;
        HighlightText = Colors[0];
    }

    private ColorSet(CustomPalette custom)
    {
        Key = Palette.Custom;
        Source = custom;
        ru = "Своя";
        en = "Custom";
        Face = Color(custom.Face);
        Core = Color(custom.Core);
        Border = Color(custom.Border);
        Colors = custom.Accents.Select(Color).ToArray();
        Text = PaletteContrast.Text(Face);
        CoreText = PaletteContrast.Text(Core);
        Subtle = PaletteContrast.Legible(Face, PaletteContrast.Blend(Face, Text, .69));
        CoreSubtle = PaletteContrast.Legible(Core, PaletteContrast.Blend(Core, CoreText, .69));
        Background = PaletteContrast.Blend(Face, Brushes.Black, Text == Brushes.Black ? .11 : .48);
        Hover = PaletteContrast.Blend(Core, CoreText, .12);
        HighlightText = PaletteContrast.Legible(Hover, Colors[0]);
        OnAccent = Colors.Select(PaletteContrast.Text).ToArray();
        Marks = Colors.Select(c => PaletteContrast.Legible(Face, c)).ToArray();
        OnMark = Marks.Select(PaletteContrast.Text).ToArray();
        MapMarks = Colors.Select(c => PaletteContrast.Legible(Core, c)).ToArray();
        MapLabels = Colors.Select(c => PaletteContrast.Legible(PaletteContrast.Blend(Core, c, 46d / 255), c)).ToArray();
    }

    private static Brush Color(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)!);
        brush.Freeze();
        return brush;
    }

    internal static readonly ColorSet[] All =
    [
        new(Palette.Iris, "Ирис", "Iris", "#111019", "#1C1B29", "#292837", "#39384A", "#484659",
            ["#C0ACFF","#94C9FF","#FFB3CC","#8ADACA","#FCBE8A","#DED9FB"]),
        new(Palette.Sea, "Мята", "Mint", "#0E1618", "#172125", "#223034", "#304449", "#3B5055",
            ["#89E2C3","#AED8F2","#E3D59E","#82D9E1","#BBBCFB","#B8E3B3"]),
        new(Palette.Glacier, "Лёд", "Ice", "#0A1320", "#121F33", "#1C2E48", "#283D5C", "#344D6A",
            ["#8BBFFF","#8AE3F2","#C8C0FF","#9AAFFF","#96EDDA","#D7E9FF"]),
        new(Palette.Apricot, "Персик", "Peach", "#1D1314", "#281C1C", "#392727", "#4C3431", "#5A403B",
            ["#FFB98D","#FF9C9C","#F9DC9D","#EBAFCC","#D6CAAC","#FFC8A9"]),
        new(Palette.Graphite, "Графит", "Graphite", "#101113", "#1C1D20", "#292A2E", "#393B40", "#4D4F55",
            ["#ECEDEF","#C4C8D0","#A6ADBB","#D7DBE3","#B6BDC8","#DCE0E3"]),
        new(Palette.Paper, "Бумага", "Paper", "#E1E3EE", "#F8F9FF", "#FFFFFF", "#EEECFB", "#D1D3E3",
            ["#6552C2","#21689E","#A43E67","#106D61","#955331","#565888"])
    ];

    internal static ColorSet Get(Palette key, CustomPalette? custom = null) =>
        key == Palette.Custom ? new ColorSet(custom ?? throw new ArgumentNullException(nameof(custom))) : All[(int)key];
}

internal sealed class Lettering
{
    internal static readonly FontFamily Onest = new(new Uri("pack://application:,,,/"), "./CBSharp;component/Assets/Onest/#Onest");
    internal static readonly FontFamily Code = new("Cascadia Mono, Consolas");
    internal static readonly Lettering[] All = [new(Onest), new(new FontFamily("Segoe UI")), new(Code)];
    internal Typeface Normal { get; }
    internal Typeface Strong { get; }
    internal Typeface Number { get; }
    private Lettering(FontFamily font)
    {
        Normal = new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        Strong = new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        Number = new Typeface(font, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    }
}
