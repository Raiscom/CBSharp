using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using static CBSharp.MenuModel;

namespace CBSharp;

internal sealed partial class Wheel : FrameworkElement
{
    internal const int Size = 580, Center = 290, Outer = 164, Inner = 56, LeafIn = 173, LeafOut = 275;
    internal const int MapWidth = 666, MapHeight = 430;
    private ColorSet palette = ColorSet.Get(Palette.Iris);
    internal ColorSet Scheme => palette;
    internal bool ToolsEnabled { get; set; }
    private string? prompt;
    // Shown in the hub while an entry has to be chosen for new text.
    internal string? Prompt
    {
        get => prompt;
        set { if (prompt == value) return; prompt = value; drawings.Clear(); InvalidateVisual(); }
    }
    private bool selected;
    // The wheel was opened with selected text that can be saved or put into an entry.
    internal bool Selected
    {
        get => selected;
        set { if (selected == value) return; selected = value; drawings.Clear(); InvalidateVisual(); }
    }
    // Tells how to replace an entry. Maybe: the program does not say whether text is selected.
    internal enum Offer { None, Selected, Maybe }
    private Offer replacing;
    internal Offer Replacing
    {
        get => replacing;
        set { if (replacing == value) return; replacing = value; drawings.Clear(); InvalidateVisual(); }
    }
    internal void Reveal(Guid id) { Model.Reveal(id); drawings.Clear(); InvalidateVisual(); }
    private Lettering lettering = Lettering.All[0];
    private Brush White => palette.Text;
    private Brush Muted => palette.Subtle;
    private Brush Paper => palette.Core;
    private Brush Line => palette.Border;
    private Brush Accent => palette.Colors[0];
    private Brush Base => palette.Background;
    private Brush Edge => palette.Border;
    private Brush Face => palette.Face;
    private Brush Light => palette.Hover;
    private Brush[] Colors => palette.Colors;
    private string T(string ru, string en) => Model.Language == UiLanguage.English ? en : ru;
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly Point Origin = new(Center, Center);
    private readonly Dictionary<(double, double, double, double), Geometry> shapes = [];
    internal MenuModel Model { get; } = new();
    internal bool IsMap => Model.IsMap;
    internal int Segments => Math.Max(2, Model.Used);
    internal int Active => Model.Active;
    internal int Hot => Model.Hot;
    internal int Used => Model.Used;
    internal int Pages => Model.Pages;
    internal int Page => Model.Page;
    internal string Query => Model.Query;
    internal Clip? Item(int slot) => Model.Item(slot);
    internal Wheel()
    {
        Width = Height = Size;
        Focusable = true;
        // The circular selection is drawn here. A keyboard focus adorner would
        // outline the entire transparent 580x580 host after pressing Alt.
        FocusVisualStyle = null;
        SnapsToDevicePixels = false;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
    }

    internal void Reset(Library library, string query = "")
    {
        StopMotion();
        if (palette.Key != library.Palette || (palette.Key == Palette.Custom && !ReferenceEquals(palette.Source, library.Custom)))
        {
            palette = ColorSet.Get(library.Palette, library.Custom);
            circleBackground = mapBackground = null;
        }
        lettering = Lettering.All[(int)library.Font];
        if (Model.Reset(library, query)) drawings.Clear();
        Width = IsMap ? MapWidth : Size;
        Height = IsMap ? MapHeight : Size;
        InvalidateVisual();
    }

    internal void Select(int slot)
    {
        if (Hot == slot) return;
        Model.Select(slot);
        InvalidateVisual();
    }

    internal void Expand(int slot, bool animate = false)
    {
        if (!Model.Folder(slot)) return;
        bool changed = Active != slot, switched = Model.Inside;
        Model.Expand(slot);
        // Hover, button down and button up can address the same folder.
        // Re-selecting it must not cancel an in-flight transition.
        if (changed)
        {
            // Going from one open folder to another must not look like a blink.
            if (animate && !IsMap) branch.Start(Center, Center, switched ? .985 : .945, switched ? .85 : .38, switched ? 90 : 128);
            else branch.Stop();
        }
        InvalidateVisual();
    }

    internal void Collapse() { branch.Stop(); Model.Collapse(); InvalidateVisual(); }
    internal void Turn(int delta, bool main = false)
    {
        branch.Stop();
        Model.Turn(delta, main);
        drawings.Clear();
        InvalidateVisual();
    }
    internal void Step(int delta) { Model.Step(delta); InvalidateVisual(); }

    private static Brush Tint(Brush brush, byte opacity)
    {
        var color = ((SolidColorBrush)brush).Color;
        return new SolidColorBrush(Color.FromArgb(opacity, color.R, color.G, color.B));
    }

    private static Pen Stroke(Brush brush, double width = 1) => new(brush, width)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
    };

    internal static Point Polar(double angle, double radius)
    {
        double a = angle * Math.PI / 180;
        return new Point(Center + radius * Math.Sin(a), Center - radius * Math.Cos(a));
    }

    internal double RootAngle(int slot) => (Segments == 4 ? 45d : 0d) + slot * 360d / Segments;
    private int ChildCount => Model.Children(Active);
    private double ChildSpan => ChildCount <= 2 ? 48 : ChildCount == 3 ? 45 : ChildCount == 4 ? 48 : 54;
    internal double ChildAngle(int i) => RootAngle(Active) + (i - (ChildCount - 1) / 2d) * ChildSpan;
    private static double Delta(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 360));

    internal int Hit(Point point)
    {
        if (IsMap) return HitMap(point);
        double dx = point.X - Center, dy = point.Y - Center;
        double r = Math.Sqrt(dx * dx + dy * dy);
        double angle = Math.Atan2(dx, -dy) * 180 / Math.PI;
        if (r <= Inner)
        {
            if (Model.CurrentPages > 1 && dy > 9 && Math.Abs(dx) > 17) return dx < 0 ? Previous : Next;
            if (ToolsEnabled && Prompt == null && !Model.Inside && Query.Length == 0 && dy <= 10 && Math.Abs(dx) > 15)
                return dx < 0 ? CaptureSelection : Safe;
            return Model.Inside ? Back : Manage;
        }
        if (r <= Outer + 3.5)
        {
            if (Used == 0) return Query.Length == 0 ? Add : None;
            for (int i = 0; i < Segments; ++i)
                if (Delta(angle, RootAngle(i)) <= 180d / Segments)
                    return i < Used ? i : Query.Length == 0 ? Add : None;
        }
        if (Model.Inside && r >= LeafIn - 4 && r <= LeafOut + 1)
            for (int i = 0; i < ChildCount; i++)
                if (Delta(angle, ChildAngle(i)) <= ChildSpan / 2) return Leaf(Active, i);
        return None;
    }

    // True circular arcs with four rounded corners, and a constant-width gap on both radii.
    private Geometry Petal(double angle, double span, double inner, double outer)
    {
        var key = (angle, span, inner, outer);
        if (shapes.TryGetValue(key, out var saved)) return saved;
        const double radius = 10, gap = 2.3;
        double start = angle - span / 2, end = angle + span / 2;
        double i0 = start + gap * 57.296 / inner, i1 = end - gap * 57.296 / inner;
        double o0 = start + gap * 57.296 / outer, o1 = end - gap * 57.296 / outer;
        double di = radius * 57.296 / inner, dO = radius * 57.296 / outer;
        var path = new StreamGeometry();
        using (var ctx = path.Open())
        {
            ctx.BeginFigure(Polar(o0 + dO, outer), true, true);
            ctx.ArcTo(Polar(o1 - dO, outer), new Size(outer, outer), 0, o1 - o0 - 2 * dO > 180, SweepDirection.Clockwise, true, true);
            ctx.QuadraticBezierTo(Polar(o1, outer), Polar(o1, outer - radius), true, true);
            ctx.LineTo(Polar(i1, inner + radius), true, false);
            ctx.QuadraticBezierTo(Polar(i1, inner), Polar(i1 - di, inner), true, true);
            ctx.ArcTo(Polar(i0 + di, inner), new Size(inner, inner), 0, i1 - i0 - 2 * di > 180, SweepDirection.Counterclockwise, true, true);
            ctx.QuadraticBezierTo(Polar(i0, inner), Polar(i0, inner + radius), true, true);
            ctx.LineTo(Polar(o0, outer - radius), true, false);
            ctx.QuadraticBezierTo(Polar(o0, outer), Polar(o0 + dO, outer), true, true);
        }
        path.Freeze();
        return shapes[key] = path;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (IsMap) { main.Draw(dc, Cached(Part.Map, Active, Hot, DrawMap)); return; }
        main.Draw(dc, Cached(Part.Circle, Active, Hot, DrawCircle));
        if (Model.Inside)
            branch.Draw(dc, Cached(Part.Children, Active, Hot >= 10 ? Hot : None, DrawLeaves));
        if (HintSide is int side && side != 0) dc.DrawDrawing(Cached(Part.Hint, side, 0, context => DrawHint(context, side)));
    }

    private const double HintWidth = 222, HintHeight = 43;
    // -1: above the circle, 1: below it, because an open folder covers the top. 0: no hint.
    internal int HintSide
    {
        get
        {
            if (IsMap || Replacing == Offer.None || Prompt != null || Query.Length > 0 || Used == 0) return 0;
            if (!Model.Inside) return -1;
            double covered = ChildSpan * ChildCount / 2 + 33;
            return Delta(RootAngle(Active), 0) >= covered ? -1 : Delta(RootAngle(Active), 180) >= covered ? 1 : 0;
        }
    }

    // Translucent, so the text behind the wheel stays visible.
    private void DrawHint(DrawingContext dc, int side)
    {
        double y = Center + side * (Outer + 12 + HintHeight / 2);
        dc.DrawRoundedRectangle(Tint(Paper, 178), Stroke(Tint(Line, 150), .8), new Rect(Center - HintWidth / 2, y - HintHeight / 2, HintWidth, HintHeight), 13, 13);
        Label(dc, T("Ctrl + левый клик по записи", "Ctrl + left-click an entry"), Center, y - 8.5, 12.5, Tint(palette.CoreText, 235), HintWidth - 16, true);
        Label(dc, Replacing == Offer.Selected ? T("заменит её выделенным текстом", "to replace it with the selection")
            : T("заменит её, если текст выделен", "to replace it if text is selected"), Center, y + 9, 11.5, Tint(palette.CoreText, 200), HintWidth - 12);
    }

    private void DrawCircleBackground(DrawingContext dc)
    {
        for (int i = 14; i >= 1; i--)
            dc.DrawEllipse(Tint(Brushes.Black, (byte)(i < 6 ? 14 : 4)), null, new Point(Center, Center + 3), Outer + i, Outer + i);
        dc.DrawEllipse(Base, Stroke(Edge, .8), Origin, Outer + 4, Outer + 4);
    }

    private void DrawCircle(DrawingContext dc)
    {
        dc.DrawDrawing(circleBackground ??= Record(DrawCircleBackground));
        if (Used == 0)
        {
            dc.DrawEllipse(Face, null, Origin, Outer, Outer);
            Label(dc, Query.Length == 0 ? T("+   Новая запись", "+   New entry") : T("Нет совпадений", "No matches"), Center, Center - 105, 15, White, 200, true);
            Label(dc, Query.Length == 0 ? "Ctrl + N" : T("Esc   Сбросить", "Esc   Clear"), Center, Center + 105, 13, Muted, 175);
        }
        else for (int i = 0; i < Segments; i++)
        {
            int index = i;
            int state = i == Active ? 2 : i == Hot ? (Model.Inside ? 3 : 1) : 0;
            dc.DrawDrawing(Cached(Part.Sector, i, state, context => DrawRoot(context, index)));
        }
        DrawHub(dc);
    }

    private void DrawRoot(DrawingContext dc, int i)
    {
        var node = Model.Node(i);
        var color = node == null ? Accent : Colors[node.Color];
        double angle = RootAngle(i);
        bool active = node != null && (i == Active || ((!node.IsFolder || !Model.Inside) && Hot == i));
        var petal = Petal(angle, 360d / Segments, Inner + 4, Outer);
        bool hover = Hot == i && !active;
        var fill = hover && palette.Source == null ? Light : Face;
        var edge = hover && palette.Source != null ? palette.Marks[node?.Color ?? 0] : Edge;
        dc.DrawGeometry(active ? color : fill, Stroke(active ? color : edge, .85), petal);
        Point p = Polar(angle, Segments <= 3 ? 109 : 111);
        if (node == null)
        {
            if (Query.Length == 0)
            {
                Label(dc, "+", p.X, p.Y - 8, 24, Muted, 35);
                Label(dc, T("Добавить", "Add"), p.X, p.Y + 15, 13, Muted, 96);
            }
            return;
        }
        var ink = palette.OnAccent[node.Color];
        var mark = palette.Marks[node.Color];
        bool compact = Segments >= 5;
        double x = p.X, y = p.Y;
        double maxWidth = Segments == 2 ? 154 : Segments == 3 ? 111 : Segments == 4 ? 100 : 92;
        if (Segments == 3 && i > 0) { x = Center + (i == 1 ? 93 : -93); y += 1; }
        if (Segments == 6 && i % 3 != 0) { x = Center + (i < 3 ? 95 : -95); y = Center + (i is 1 or 5 ? -54 : 54); }
        if (Segments == 6 && i % 3 == 0) maxWidth = 92;
        if (node.IsFolder)
        {
            FolderIcon(dc, x, y - (compact ? 17 : 20), compact ? .86 : 1, active ? ink : mark, active ? color : palette.OnMark[node.Color], i + 1);
            Label(dc, node.Name, x, y + (compact ? 9 : 6), compact ? 12.5 : 14.5, active ? ink : White, maxWidth, true, compact ? 2 : 1);
            if (!compact)
            {
                var caption = active ? ink : Muted;
                if (active && palette.Source == null) caption = Tint(ink, 185);
                Label(dc, Amount(node.Children.Count), x, y + 26, 11.5, caption, maxWidth);
            }
        }
        else
        {
            NumberMark(dc, x, y - 18, i + 1, active ? ink : mark, node.Entry!.Pinned);
            Label(dc, node.Name, x, y + 10, compact ? 12.5 : 13, active ? ink : White, maxWidth, true, 2);
        }
    }

    private string Amount(int count)
    {
        if (Model.Language == UiLanguage.English) return count == 1 ? "1 entry" : count + " entries";
        int n = count % 100;
        string word = n is >= 11 and <= 14 ? "записей" : (count % 10) switch { 1 => "запись", 2 or 3 or 4 => "записи", _ => "записей" };
        return count + " " + word;
    }

    private void DrawLeaves(DrawingContext dc)
    {
        int index = Model.Node(Active)!.Color;
        var accent = Colors[index];
        var ink = palette.OnAccent[index];
        // A solid bridge keeps the pointer on the same popup between the two levels.
        dc.DrawGeometry(Base, null, Petal(RootAngle(Active), ChildSpan * ChildCount, Outer - 1, LeafOut + 3));
        for (int i = 0; i < ChildCount; i++)
        {
            int id = Leaf(Active, i);
            var item = Item(id)!;
            double angle = ChildAngle(i);
            Point p = Polar(angle, (LeafIn + LeafOut) / 2.0);
            bool active = Hot == id;
            var petal = Petal(angle, ChildSpan, LeafIn, LeafOut);
            dc.DrawGeometry(active ? accent : Face, Stroke(active ? accent : Tint(accent, 125)), petal);
            double width = 105 - 17 * Math.Abs(Math.Sin(angle * Math.PI / 180));
            NumberMark(dc, p.X, p.Y - 18, i + 1, active ? ink : palette.Marks[index], false);
            Label(dc, item.Title, p.X, p.Y + 9, 13, active ? ink : White, width, true, 2);
        }
    }

    private void DrawHub(DrawingContext dc)
    {
        var highlight = Hot is Manage or Back;
        dc.DrawEllipse(highlight ? Light : Paper, Stroke(Line), Origin, Inner - 1, Inner - 1);
        if (Query.Length > 0)
        {
            Label(dc, Query, Center, Center - 10, 13, palette.CoreText, 89, true, 2);
            PageLabel(dc, Page, Pages);
        }
        else if (Item(Hot) is Clip preview)
        {
            Label(dc, Summary(preview.Body), Center, Center - (ToolsEnabled ? 8 : 0), 12, palette.CoreText, 85, false, ToolsEnabled ? 3 : 4);
            if (!ToolsEnabled) return;
            if (Selected) Label(dc, T("Ctrl: замена", "Ctrl: replace"), Center, Center + 35, 10.5, palette.MapMarks[0], 76);
            else
            {
                Glyph(dc, Center - 17, Center + 35, "edit", palette.CoreSubtle, .52);
                Label(dc, "Ctrl", Center + 6, Center + 35, 10.5, palette.CoreSubtle, 34);
            }
            return;
        }
        else if (Prompt != null && !Model.Inside)
        {
            Label(dc, Prompt, Center, Center - 14, 12, palette.CoreText, 87, true, 2);
            Label(dc, T("Отмена", "Cancel"), Center, Center + 11, 11.5, highlight ? palette.HighlightText : palette.CoreSubtle, 87);
            if (Model.CurrentPages > 1) PageLabel(dc, Model.CurrentPage, Model.CurrentPages);
        }
        else
        {
            int offset = Model.CurrentPages > 1 ? -11 : 0;
            if (ToolsEnabled && !Model.Inside)
            {
                if (Selected) dc.DrawEllipse(Tint(palette.MapMarks[0], 60), null, new Point(Center - 30, Center - 10 + offset), 11, 11);
                Glyph(dc, Center - 30, Center - 10 + offset, "plus", Hot == CaptureSelection ? palette.HighlightText : Selected ? palette.MapMarks[0] : palette.CoreText, .86);
                Glyph(dc, Center + 30, Center - 10 + offset, "lock", Hot == Safe ? palette.HighlightText : palette.CoreText, .87);
            }
            Glyph(dc, Center, Center - 10 + offset, Model.Inside ? "back" : "edit", highlight ? palette.HighlightText : palette.CoreText, .94);
            var title = Hot == Safe ? "Pass Safe" : Hot == CaptureSelection ? T("Сохранить", "Save") :
                Model.Inside ? T("Назад", "Back") : T("Редактор", "Editor");
            Label(dc, title, Center, Center + 12 + offset, 12, highlight || Hot is Safe or CaptureSelection ? palette.HighlightText : palette.CoreSubtle, 87, true);
            if (Model.CurrentPages > 1)
                PageLabel(dc, Model.CurrentPage, Model.CurrentPages);
        }
        if (Model.CurrentPages > 1)
        {
            double side = Model.CurrentPages > 99 ? 41 : 30;
            Glyph(dc, Center - side, Center + 24, "left", Hot == Previous ? palette.CoreText : palette.CoreSubtle, .72);
            Glyph(dc, Center + side, Center + 24, "right", Hot == Next ? palette.CoreText : palette.CoreSubtle, .72);
        }
    }

    // Up to 1,667 pages fit between the arrows.
    private void PageLabel(DrawingContext dc, int page, int pages) =>
        Label(dc, $"{page + 1} / {pages}", Center, Center + 24, pages > 999 ? 10.5 : 11.5, palette.CoreSubtle, pages > 99 ? 72 : 50);

    private static string Summary(string body) => (body.Length <= 160 ? body : body[..160] + "…").ReplaceLineEndings(" ↵ ").Replace('\t', ' ');
    private void FolderIcon(DrawingContext dc, double x, double y, double scale, Brush color, Brush digit, int number)
    {
        dc.PushTransform(new TranslateTransform(x, y));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(Tint(color, 165), null, Geometry.Parse("M-14,-7 Q-14,-11 -10,-11 H-5 Q-3,-11 -2,-9 L0,-7 H10 Q14,-7 14,-3 V6 Q14,10 10,10 H-10 Q-14,10 -14,6 Z"));
        dc.DrawRoundedRectangle(color, null, new Rect(-14, -5, 28, 16), 3.2, 3.2);
        Label(dc, number.ToString(), 0, 2.5, 11.5, digit, 20, true);
        dc.Pop();
        dc.Pop();
    }

    private void NumberMark(DrawingContext dc, double x, double y, int number, Brush brush, bool pinned)
    {
        if (pinned) Glyph(dc, x - 11, y, "pin", brush, .63);
        Label(dc, number.ToString("00"), x + (pinned ? 6 : 0), y, 12.5, brush, 30, mono: true);
    }

    private static void Glyph(DrawingContext dc, double x, double y, string icon, Brush color, double scale = 1)
    {
        string data = icon switch
        {
            "back" => "M-2,-7 L-9,0 -2,7 M-9,0 H4 Q9,0 9,5",
            "left" => "M3,-6 L-3,0 3,6", "right" => "M-3,-6 L3,0 -3,6",
            "pin" => "M-4,-8 L5,-8 M-3,-8 V-2 L-6,2 H6 L3,-2 V-8 M0,2 V8",
            "plus" => "M-7,0 H7 M0,-7 V7",
            "lock" => "M-7,-1 H7 V8 H-7 Z M-4,-1 V-5 A4,4 0 0 1 4,-5 V-1 M0,3 V5",
            "map" => "M-8,0 H-2 Q0,0 0,-3 Q0,-6 3,-6 H8 M-2,0 Q0,0 0,3 Q0,6 3,6 H8",
            _ => "M-8,8 L-7,3 4,-8 Q5,-9 6,-8 L8,-6 Q9,-5 8,-4 L-3,7 Z M2,-6 L6,-2 M1,8 H9"
        };
        dc.PushTransform(new TranslateTransform(x, y));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(null, Stroke(color, 1.8), Geometry.Parse(data));
        dc.Pop();
        dc.Pop();
    }

    private void Label(DrawingContext dc, string text, double x, double y, double size, Brush color, double width,
        bool bold = false, int lines = 1, bool left = false, bool mono = false)
    {
        var formatted = new FormattedText(text, Culture, FlowDirection.LeftToRight, mono ? lettering.Number : bold ? lettering.Strong : lettering.Normal,
            size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            TextAlignment = left ? TextAlignment.Left : TextAlignment.Center, MaxTextWidth = width, MaxLineCount = lines,
            Trimming = TextTrimming.CharacterEllipsis
        };
        dc.DrawText(formatted, new Point(left ? x : x - width / 2, y - formatted.Height / 2));
    }
}
