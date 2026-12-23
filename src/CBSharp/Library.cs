using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Windows.Input;

namespace CBSharp;

internal sealed record Shortcut(ModifierKeys Modifiers, Key Key)
{
    internal static readonly Shortcut Default = new(ModifierKeys.Alt, Key.S);
    [JsonIgnore]
    internal bool IsValid =>
        (Modifiers & (ModifierKeys.Alt | ModifierKeys.Control)) != 0 &&
        (Modifiers & ~(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)) == 0 &&
        !IsReserved &&
        Key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F1 and <= Key.F11 or Key.Space;

    internal bool IsReserved =>
        (Modifiers == ModifierKeys.Control && Key is Key.C or Key.V or Key.X or Key.Z or Key.Y or Key.A or Key.N or Key.F) ||
        (Modifiers == ModifierKeys.Alt && Key is Key.F4 or Key.Space or >= Key.D1 and <= Key.D9);

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(Key is >= Key.D0 and <= Key.D9 ? (Key - Key.D0).ToString() : Key.ToString());
        return string.Join(" + ", parts);
    }
}

internal sealed record Clip(Guid Id, string Title, string Body, string Group, bool Pinned = false, bool Example = false)
{
    internal const int TitleLimit = 72, GroupLimit = 32, BodyLimit = 64000;

    public void Validate()
    {
        if (Id == Guid.Empty || !ValidLabel(Title, TitleLimit) || !ValidLabel(Group, GroupLimit)
            || string.IsNullOrWhiteSpace(Body) || Body.Length > BodyLimit || Body.Contains('\0'))
            throw new InvalidDataException(Ui.T("Проверьте название, группу и текст карточки.", "Check the title, folder and text."));
    }

    private static bool ValidLabel(string? value, int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit && !value.Any(char.IsControl);

    internal static bool CanPaste(string text) => !string.IsNullOrWhiteSpace(text) &&
        !text.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');

    internal static string SuggestTitle(string text)
    {
        var line = text.Trim().Split(['\r', '\n'], 2)[0].Replace('\t', ' ');
        if (line.Length <= TitleLimit) return line;
        int n = char.IsHighSurrogate(line[TitleLimit - 1]) ? TitleLimit - 1 : TitleLimit;
        return line[..n].Trim();
    }
}

internal enum MenuLayout { Folders, Direct, Map }

internal sealed record Library
{
    internal const int MaxClips = 10000;
    internal const string Commands = "Команды", Texts = "Тексты", Paths = "Пути";
    internal static bool IsCommandGroup(string name) => Comparer.Equals(name, Commands) || Comparer.Equals(name, "Commands");
    internal string DefaultGroup => Language == UiLanguage.English ? "Phrases" : "Фразы";
    private static readonly string[] RuGroups = ["Шаблоны", "Фразы", "Символы"];
    private static readonly string[] EnGroups = ["Templates", "Phrases", "Symbols"];
    private string[] BuiltIns => Language == UiLanguage.English ? EnGroups : RuGroups;
    internal static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    [JsonRequired] public int Version { get; init; } = 1;
    public MenuLayout Layout { get; init; } = MenuLayout.Folders;
    public UiLanguage Language { get; init; } = UiLanguage.Russian;
    public Palette Palette { get; init; } = Palette.Iris;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CustomPalette? Custom { get; init; }
    internal int FolderColor(int index) => index % (Palette == Palette.Custom ? CustomPalette.Count : 5);
    public DialFont Font { get; init; } = DialFont.Onest;
    public Shortcut Shortcut { get; init; } = Shortcut.Default;
    public string? RecentFolder { get; init; }
    public long SecretLifetimeSeconds { get; init; }
    public long VaultSessionSeconds { get; init; } = 120;
    public bool ExcludeFromHistory { get; init; } = true;
    public bool DirectInput { get; init; } = true;
    public bool CheckUpdates { get; init; } = true;
    // The version the user has postponed. It is still offered in the menu, but no window opens by itself.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PostponedUpdate { get; init; }
    // The version whose list of changes was shown last.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SeenVersion { get; init; }
    [JsonRequired] public List<Clip> Items { get; init; } = [];

    internal static Library Starter() => Samples.Create(UiLanguage.Russian);

    internal void Validate()
    {
        if (Version != 1 || !Enum.IsDefined(Layout) || !Enum.IsDefined(Language) || !Enum.IsDefined(Palette)
            || (Palette == Palette.Custom && Custom == null) || !Enum.IsDefined(Font) || Shortcut?.IsValid != true
            || SecretLifetimeSeconds is < 0 or > VaultStore.MaxSeconds || VaultSessionSeconds is < 1 or > VaultStore.MaxSeconds
            || Items == null)
            throw new InvalidDataException(Ui.T("Неверная версия или настройки библиотеки.", "Invalid library version or preferences."));
        if (Items.Count > MaxClips)
            throw new InvalidDataException(Ui.T("В библиотеке может быть до 10 000 записей. Удалите лишние.", "The library holds up to 10,000 entries. Delete some first."));
        Custom?.Validate();
        var ids = new HashSet<Guid>();
        foreach (Clip item in Items)
        {
            if (item == null || !ids.Add(item.Id))
                throw new InvalidDataException(Ui.T("В файле есть повреждённые или повторяющиеся записи.", "The file contains corrupted or duplicate entries."));
            item.Validate();
        }
    }

    internal IEnumerable<string> Groups() => Items.Select(x => x.Group).Distinct(Comparer)
        .OrderBy(x => { int i = Array.FindIndex(BuiltIns, value => Comparer.Equals(value, x)); return i < 0 ? BuiltIns.Length : i; })
        .ThenBy(x => x, Comparer);

    internal string NormalizeGroup(string group) =>
        Groups().Concat(BuiltIns).FirstOrDefault(s => Comparer.Equals(s, group.Trim())) ?? group.Trim();

    // Try the other keyboard layout only when the query as typed finds nothing.
    internal List<Clip> Filter(string? group, bool pinned, string query)
    {
        var found = Find(group, pinned, query);
        return found.Count > 0 || string.IsNullOrWhiteSpace(query) ? found : Find(group, pinned, SearchText.SwapLayout(query));
    }

    private List<Clip> Find(string? group, bool pinned, string query)
    {
        var terms = SearchText.Fold(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return Items.Where(item =>
            (!pinned || item.Pinned) &&
            (group == null || Comparer.Equals(group, item.Group)) &&
            terms.All(t => SearchText.Fold(item.Title).Contains(t, StringComparison.OrdinalIgnoreCase)
                || SearchText.Fold(item.Body).Contains(t, StringComparison.OrdinalIgnoreCase)
                || SearchText.Fold(item.Group).Contains(t, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(item => item.Pinned)
            .ThenByDescending(item => terms.Length > 0 && SearchText.Fold(item.Title).StartsWith(terms[0], StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    internal Library Upsert(Clip item)
    {
        var items = Items.ToList();
        int index = items.FindIndex(x => x.Id == item.Id);
        if (index >= 0) items[index] = item;
        else items.Insert(0, item);
        return this with { Items = items };
    }

    internal Library Without(Guid id) => this with { Items = Items.Where(x => x.Id != id).ToList() };

    // Indexes describe the list before the removal, in ascending order.
    internal Library Restore(IEnumerable<(int Index, Clip Item)> removed)
    {
        var items = Items.ToList();
        foreach (var (index, item) in removed)
            if (items.All(x => x.Id != item.Id)) items.Insert(Math.Min(index, items.Count), item);
        return this with { Items = items };
    }

    internal Library Move(Clip item, Clip target)
    {
        if (item.Pinned != target.Pinned || item.Id == target.Id) return this;
        var items = Items.ToList();
        int index = items.IndexOf(target);
        if (index < 0 || !items.Remove(item)) return this;
        items.Insert(index, item);
        return this with { Items = items };
    }

    internal Library Merge(Library other)
    {
        other.Validate();
        var items = Items.ToList();
        var keys = items.Select(x => (x.Title, x.Body, x.Group)).ToHashSet();
        foreach (var item in other.Items)
            if (keys.Add((item.Title, item.Body, item.Group)))
                items.Add(item with { Id = Guid.NewGuid(), Example = false });
        return this with { Items = items };
    }
}
