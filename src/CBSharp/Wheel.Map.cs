using System;
using System.Windows;
using System.Windows.Media;
using static CBSharp.MenuModel;

namespace CBSharp;

internal sealed partial class Wheel
{
    private static readonly Rect SwitchRect = new(504, 24, 132, 29);
    private static readonly Point MapHub = new(87, 215);
    internal Point FolderPosition(int branch) => new(267, 215 + (branch - (Used - 1) * .5) * (Used == 2 ? 156 : 108));
    internal Point CommandPosition(int branch, int child) => new(506, FolderPosition(branch).Y + (child - (Model.Children(branch) - 1) * .5) * 32);

    private int HitMap(Point p)
    {
        if (ToolsEnabled && p.Y is >= 21 and <= 56 && p.X is >= 308 and < 499)
            return p.X < 410 ? CaptureSelection : Safe;
        if (SwitchRect.Contains(p)) return Layout;
        if ((p - MapHub).Length <= 42) return Manage;
        if (Model.CurrentPages > 1 && p.Y > 372 && p.Y < 410)
        {
            if (p.X is >= 518 and <= 555) return Previous;
            if (p.X is >= 600 and <= 638) return Next;
        }
        if (Used == 0) return Query.Length == 0 && p.X > 170 && p.Y is > 170 and < 260 ? Add : None;
        for (int i = 0; i < Used; ++i)
        {
            var f = FolderPosition(i);
            if (Math.Abs(p.X - f.X) < 87 && Math.Abs(p.Y - f.Y) < 21) return i;
            for (int j = 0; j < Model.Children(i); j++)
            {
                var c = CommandPosition(i, j);
                if (Math.Abs(p.Y - c.Y) <= 15 && p.X >= 387 && p.X <= 635) return Leaf(i, j);
            }
        }
        return None;
    }

    private static void Connect(DrawingContext dc, Point p, Point q, Brush color, double width)
    {
        var path = new StreamGeometry();
        double middle = (q.X + p.X) / 2;
        using (var ctx = path.Open())
        {
            ctx.BeginFigure(p, false, false);
            ctx.BezierTo(new Point(middle, p.Y), new Point(middle, q.Y), q, true, true);
        }
        dc.DrawGeometry(null, Stroke(color, width), path);
    }

    private void DrawMapBackground(DrawingContext dc)
    {
        const double w = MapWidth - 24, h = MapHeight - 24;
        for (int i = 10; i > 0; i--)
            dc.DrawRoundedRectangle(Tint(Brushes.Black, 10), null, new Rect(12 - i, 14 - i, w + i * 2, h + i * 2), 20 + i, 20 + i);
        dc.DrawRoundedRectangle(Paper, Stroke(Edge), new Rect(12, 12, w, h), 19, 19);
        var dot = Tint(palette.CoreSubtle, 44);
        for (int x = 33; x < 640; x += 18)
            for (int y = 71; y <= 361; y += 18)
                dc.DrawEllipse(dot, null, new Point(x, y), .7, .7);

        Glyph(dc, 42, 39, "map", palette.MapMarks[0], .95);
    }

    private void DrawMap(DrawingContext dc)
    {
        dc.DrawDrawing(mapBackground ??= Record(DrawMapBackground));
        Label(dc, Query.Length == 0 ? T("Карта", "Map") : T("Поиск   /   ", "Search   /   ") + Query, 63, 38, 15, palette.CoreText, ToolsEnabled ? 236 : 425, true, left: true);
        if (ToolsEnabled)
        {
            var first = Selected || Hot == CaptureSelection ? palette.MapMarks[0] : palette.CoreSubtle;
            var second = Hot == Safe ? palette.MapMarks[0] : palette.CoreSubtle;
            if (Selected) dc.DrawEllipse(Tint(first, Hot == CaptureSelection ? (byte)95 : (byte)60), null, new Point(318, 39), 10, 10);
            Glyph(dc, 318, 39, "plus", first, .8);
            Label(dc, T("Сохранить", "Save"), 366, 38, 12, first, 80);
            Glyph(dc, 422, 38, "lock", second, .8);
            Label(dc, "Pass Safe", 466, 38, 12, second, 70);
        }
        if (Hot == Layout) dc.DrawRoundedRectangle(Light, null, SwitchRect, 7, 7);
        Label(dc, T("Сменить вид", "Switch view"), 562, 38, 12.5, Hot == Layout ? (palette.Source == null ? White : palette.HighlightText) : palette.CoreSubtle, 90);
        Label(dc, "F3", 620, 38, 12, palette.CoreSubtle, 22, mono: true);

        if (Used == 0)
        {
            Connect(dc, MapHub, new Point(205, 215), Line, 2);
            Label(dc, Query.Length == 0 ? T("+   Создать первую запись", "+   Create your first entry") : T("Нет совпадений", "No matches"), 225, 215, 15, palette.CoreText, 340, true, left: true);
        }

        for (int i = 0; i < Used; ++i)
        {
            var node = Model.Node(i)!;
            var color = Colors[node.Color];
            var mark = palette.MapMarks[node.Color];
            var label = palette.MapLabels[node.Color];
            Point f = FolderPosition(i);
            bool active = BranchOf(Hot) == i || (Model.Inside && i == Active && Hot < 0);
            Connect(dc, MapHub, new Point(f.X - 83, f.Y), Tint(mark, active ? (byte)255 : (byte)145), active ? 2.4 : 1.7);

            for (int j = 0; j < Model.Children(i); j++)
            {
                int slot = Leaf(i, j);
                var item = Item(slot)!;
                bool selected = Hot == slot;
                Point c = CommandPosition(i, j);
                Connect(dc, new Point(f.X + 82, f.Y), new Point(398, c.Y), Tint(mark, selected ? (byte)255 : (byte)140), selected ? 2 : 1.35);
                if (selected) dc.DrawRoundedRectangle(Tint(color, 35), Stroke(Tint(color, 85)), new Rect(388, c.Y - 14, 246, 28), 7, 7);
                dc.DrawEllipse(mark, null, new Point(398, c.Y), 2.4, 2.4);
                Label(dc, item.Title, 412, c.Y - .3, 13.5, selected ? label : palette.CoreText, 189, selected, left: true);
                if (active) Label(dc, (j + 1).ToString(), 618, c.Y, 12, mark, 18, mono: true);
            }

            var rect = new Rect(f.X - 84, f.Y - 20, 168, 40);
            dc.DrawRoundedRectangle(Paper, null, rect, 11, 11);
            dc.DrawRoundedRectangle(Tint(color, active ? (byte)46 : (byte)19), Stroke(Tint(color, active ? (byte)235 : (byte)95)), rect, 11, 11);
            FolderIcon(dc, f.X - 62, f.Y, .75, color, palette.OnAccent[node.Color], i + 1);
            Label(dc, node.Name, f.X - 43, f.Y - 1, 13, label, 99, true, left: true);
            Label(dc, node.Children.Count.ToString(), f.X + 64, f.Y, 12, label, 31, mono: true);
        }

        dc.DrawEllipse(Hot == Manage ? Accent : Face, Stroke(Hot == Manage ? Accent : Edge), MapHub, 39, 39);
        Glyph(dc, MapHub.X, MapHub.Y - 8, "edit", Hot == Manage ? palette.OnAccent[0] : White, .94);
        Label(dc, T("Записи", "Entries"), MapHub.X, MapHub.Y + 12, 12, Hot == Manage ? palette.OnAccent[0] : White, 76, true);
        bool editable = ToolsEnabled && Item(Hot) != null;
        string hint = Item(Hot) is Clip itemHot ? Summary(itemHot.Body) : Prompt != null ? Prompt :
            Replacing == Offer.Selected ? T("Ctrl + левый клик по записи заменит её выделенным текстом", "Ctrl + left-click an entry to replace it with the selection") :
            Replacing == Offer.Maybe ? T("Ctrl + левый клик по записи заменит её, если текст выделен", "Ctrl + left-click an entry to replace it if text is selected") :
            Model.HasChildPages ? T("Колёсико листает содержимое папки", "Scroll to browse this folder") : T("Начните печатать для поиска", "Type to search");
        Label(dc, hint, 36, 393, 12.5, Item(Hot) == null ? palette.CoreSubtle : palette.CoreText, editable ? 300 : 472, left: true);
        if (editable) Label(dc, Selected ? T("Ctrl + щелчок: замена", "Ctrl + click: replace") : T("Ctrl + щелчок: изменить", "Ctrl + click: edit"), 428, 393, 12, palette.CoreSubtle, 164);
        if (Model.CurrentPages > 1)
        {
            Glyph(dc, 539, 393, "left", Hot == Previous ? palette.CoreText : palette.CoreSubtle, .8);
            Label(dc, $"{Model.CurrentPage + 1} / {Model.CurrentPages}", 577, 393, 12, palette.CoreText, 61);
            Glyph(dc, 617, 393, "right", Hot == Next ? palette.CoreText : palette.CoreSubtle, .8);
        }
    }
}
