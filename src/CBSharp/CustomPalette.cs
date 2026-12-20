using System;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace CBSharp;

// A draft, a saved palette and a preview can coexist. Each edit creates a new snapshot.
internal sealed record CustomPalette(string Face, string Core, string Border, string[] Accents)
{
    internal const int Count = 6;
    internal const int Surface = Count, Center = Count + 1, Outline = Count + 2;
    internal static CustomPalette From(ColorSet source) =>
        new(Hex(source.Face), Hex(source.Core), Hex(source.Border), source.Colors.Select(Hex).ToArray());

    private static string Hex(Brush brush) => ToHex(((SolidColorBrush)brush).Color);
    internal static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    internal static bool Valid(string? text) => text is { Length: 7 } && text[0] == '#' && text.Skip(1).All(Uri.IsHexDigit);

    internal void Validate()
    {
        if (!Valid(Face) || !Valid(Core) || !Valid(Border) || Accents is not { Length: Count } || !Accents.All(Valid))
            throw new InvalidDataException(Ui.T("Проверьте цвета своей палитры.", "Check the custom palette colors."));
    }

    internal string this[int slot] => slot switch
    {
        Surface => Face,
        Center => Core,
        Outline => Border,
        _ => Accents[slot]
    };

    internal CustomPalette Change(int slot, string hex)
    {
        if (!Valid(hex)) throw new ArgumentException("Expected #RRGGBB", nameof(hex));
        if (this[slot] == hex) return this;
        if (slot == Surface) return this with { Face = hex };
        if (slot == Center) return this with { Core = hex };
        if (slot == Outline) return this with { Border = hex };
        var next = Accents.ToArray();
        next[slot] = hex;
        return this with { Accents = next };
    }
}

internal static class PaletteContrast
{
    internal static SolidColorBrush Brush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    internal static SolidColorBrush Blend(Brush background, Brush foreground, double amount)
    {
        Color a = ((SolidColorBrush)background).Color, b = ((SolidColorBrush)foreground).Color;
        byte Mix(byte start, byte end) => (byte)Math.Round(start + (end - start) * amount);
        return Brush(Color.FromRgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B)));
    }

    private static double Luminance(Brush background)
    {
        Color c = ((SolidColorBrush)background).Color;
        return .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB;
    }

    internal static double Ratio(Brush first, Brush second)
    {
        double a = Luminance(first) + .05, b = Luminance(second) + .05;
        return Math.Max(a, b) / Math.Min(a, b);
    }

    internal static Brush Text(Brush background) =>
        Luminance(background) > .17913 ? Brushes.Black : Brushes.White;

    // Keep an accent as chosen for fills. Only move a small label towards black
    // or white when it would disappear against a similar background.
    internal static Brush Legible(Brush background, Brush preferred)
    {
        if (Ratio(background, preferred) >= 4.5) return preferred;
        var target = Text(background);
        for (int step = 1; step < 10; step++)
        {
            var mixed = Blend(preferred, target, step / 10d);
            if (Ratio(background, mixed) >= 4.5) return mixed;
        }
        return target;
    }
}
