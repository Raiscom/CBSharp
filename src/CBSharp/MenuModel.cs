using System;
using System.Collections.Generic;
using System.Linq;

namespace CBSharp;

internal sealed record MenuNode(string Name, int Color, Clip? Entry, IReadOnlyList<Clip> Children)
{
    internal bool IsFolder => Entry == null;
}

// Positive addresses 0..5 denote the inner ring. Each branch has its own block of ten addresses.
internal sealed class MenuModel
{
    internal const int None = -1, Manage = -2, Previous = -3, Next = -4, Back = -5, Layout = -6, Add = -7;
    internal const int CaptureSelection = -8, Safe = -9;
    internal static int Leaf(int branch, int offset) => (branch + 1) * 10 + offset;
    internal static int BranchOf(int slot) => slot < 10 ? slot : slot / 10 - 1;
    internal static MenuLayout NextLayout(MenuLayout layout) => layout switch
    {
        MenuLayout.Folders => MenuLayout.Map, MenuLayout.Map => MenuLayout.Direct, _ => MenuLayout.Folders
    };
    internal static string LayoutName(MenuLayout layout) => layout switch
    {
        MenuLayout.Map => Ui.T("Карта", "Map"), MenuLayout.Direct => Ui.T("Записи", "Entries"), _ => Ui.T("Папки", "Folders")
    };

    private readonly int[] offsets = new int[6];
    private IReadOnlyList<MenuNode> roots = [];
    private Library? source;
    internal MenuLayout Mode { get; private set; }
    internal UiLanguage Language => source?.Language ?? UiLanguage.Russian;
    internal bool IsMap => Mode == MenuLayout.Map;
    internal string Query { get; private set; } = "";
    internal int Capacity => IsMap ? 3 : 6;
    internal int Page { get; private set; }
    internal int Pages => Math.Max(1, (roots.Count + Capacity - 1) / Capacity);
    internal int Used => Math.Min(Capacity, roots.Count - Page * Capacity);
    internal int Active { get; private set; } = None;
    internal int Hot { get; private set; } = None;
    internal int Total { get; private set; }
    internal int ChildCapacity => IsMap ? 3 : 6;
    internal bool Inside => Active >= 0;
    internal bool HasChildPages => Inside && ChildPages(Active) > 1;
    internal int CurrentPage => HasChildPages ? ChildPage(Active) : Page;
    internal int CurrentPages => HasChildPages ? ChildPages(Active) : Pages;

    // Edits replace the library snapshot. Reopening an unchanged menu only
    // needs to reset selection and paging, even for a large library.
    internal bool Reset(Library library, string query = "")
    {
        bool reuse = ReferenceEquals(source, library) && query.Length == 0 && Query.Length == 0;
        bool firstPage = Page == 0 && !offsets.Any(offset => offset != 0);
        Query = query;
        Mode = library.Layout;
        Page = 0;
        ClearBranch();
        if (reuse) return !firstPage;
        source = library;
        var list = library.Filter(null, false, query);
        Total = list.Count;
        var colors = library.Groups().Select((s, i) => (s, i)).ToDictionary(x => x.s, x => library.FolderColor(x.i), Library.Comparer);
        MenuNode Direct(Clip c) => new(c.Title, colors[c.Group], c, []);
        if (Mode == MenuLayout.Direct || (!IsMap && query.Length > 0))
            roots = library.Palette == Palette.Custom
                ? list.Select((item, index) => new MenuNode(item.Title, index % Capacity, item, [])).ToList()
                : list.Select(Direct).ToList();
        else
        {
            var pinned = list.Where(c => c.Pinned).ToList();
            var nodes = new List<MenuNode>();
            // Six pinned entries fill the first page and push every folder off it.
            bool crowded = pinned.Count >= Capacity && pinned.Count < list.Count;
            if (pinned.Count != 0 && (IsMap || crowded)) nodes.Add(new MenuNode(Language == UiLanguage.English ? "Pinned" : "Быстрые", 5, null, pinned));
            else nodes.AddRange(pinned.Select(Direct));
            var groups = list.Where(c => !c.Pinned).ToLookup(c => c.Group, Library.Comparer);
            foreach (var name in library.Groups())
                if (groups.Contains(name)) nodes.Add(new MenuNode(name, colors[name], null, groups[name].ToList()));
            roots = nodes;
        }
        if (query.Length > 0 && Used != 0)
        {
            if (IsMap) Expand(0);
            Hot = IsMap ? Leaf(0, 0) : 0;
        }
        return true;
    }

    // Opens the page and folder that hold the entry.
    internal void Reveal(Guid id)
    {
        for (int i = 0; i < roots.Count; i++)
        {
            int child = roots[i].Children.ToList().FindIndex(x => x.Id == id);
            if (child < 0 && roots[i].Entry?.Id != id) continue;
            ClearBranch();
            Page = i / Capacity;
            int slot = i % Capacity;
            if (child < 0) { Hot = slot; return; }
            Active = slot;
            offsets[slot] = child / ChildCapacity;
            Hot = Leaf(slot, child % ChildCapacity);
            return;
        }
    }

    internal MenuNode? Node(int slot) => slot >= 0 && slot < Used ? roots[Page * Capacity + slot] : null;
    internal bool Folder(int slot) => Node(slot)?.IsFolder == true;
    internal int ChildPages(int slot) => Math.Max(1, ((Node(slot)?.Children.Count ?? 0) + ChildCapacity - 1) / ChildCapacity);
    internal int ChildPage(int slot) => Folder(slot) ? offsets[slot] : 0;
    internal int Children(int slot) => Math.Min(ChildCapacity, (Node(slot)?.Children.Count ?? 0) - ChildPage(slot) * ChildCapacity);
    internal Clip? Item(int slot)
    {
        if (slot < 10) return Node(slot)?.Entry;
        int b = BranchOf(slot);
        if ((!IsMap && b != Active) || !Folder(b) || slot % 10 >= Children(b)) return null;
        return Node(b)!.Children[ChildPage(b) * ChildCapacity + slot % 10];
    }

    internal void Select(int slot) => Hot = slot;

    internal void Expand(int slot)
    {
        if (!Folder(slot)) return;
        Active = slot;
        Hot = slot;
    }

    internal void Collapse() => Active = Hot = None;

    private void ClearBranch()
    {
        Array.Clear(offsets);
        Collapse();
    }

    internal void Turn(int delta, bool main = false)
    {
        if (!main && HasChildPages)
        {
            offsets[Active] = (offsets[Active] + ChildPages(Active) + delta) % ChildPages(Active);
            Hot = None;
        }
        else if (Pages > 1)
        {
            Page = (Page + Pages + delta) % Pages;
            ClearBranch();
        }
    }

    internal int Number(int index)
    {
        if (Inside) return index >= 0 && index < Children(Active) ? Leaf(Active, index) : None;
        return index >= 0 && index < Used ? index : None;
    }

    internal void Step(int delta)
    {
        int count = Inside ? Children(Active) : Used;
        if (count < 1) return;
        int previous = Inside ? (Hot >= 10 ? Hot % 10 : None) : Hot;
        Hot = Number(previous < 0 || previous >= count ? delta > 0 ? 0 : count - 1 : (previous + delta + count) % count);
    }

    internal int DefaultSlot => Item(Hot) != null ? Hot : !Inside && Folder(Hot) ? Hot : Number(0);
}
