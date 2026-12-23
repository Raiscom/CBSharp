using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace CBSharp.Tests;

internal static partial class Program
{
    private static int total;
    private static string output = "";

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (args is ["--check-shortcut"]) return IsolatedWindows.CheckShortcut();
            if (args is ["--check-fallback"]) return IsolatedWindows.CheckShortcut('B');
            if (args is ["--check-space"]) return IsolatedWindows.CheckShortcut(' ');
            if (args is ["--check-alt-s"]) return IsolatedWindows.CheckShortcut('S', false);
            if (args is ["--measure-wheel"]) return WheelMeasurements.Run();
            if (args is ["--isolated-windows"]) return IsolatedWindows.Run();
            if (args is ["--direct-input"]) return DirectInputChecks.Run();
            if (args is ["--safe-input"]) return DirectInputChecks.Run(protectedField: true);
            if (args is ["--protected-pad"]) return DirectInputChecks.Pad(true);
            if (args is ["--alt-s-input"]) return DirectInputChecks.Run(true);
            if (args is ["--hotkey-input"]) return DirectInputChecks.Run(altS: true, simulate: true);
            if (args is ["--copy-input"]) return DirectInputChecks.Run(copying: true);
            if (args is ["--flicker"]) return DirectInputChecks.Run(frames: true);
            if (args is ["--backdrop"]) return DirectInputChecks.CopyPad(true);
            if (args is ["--long-page"]) return DirectInputChecks.Run(browser: true, heavy: true);
            if (args is ["--real-mouse"]) return DirectInputChecks.Run(browser: true);
            if (args is ["--selection-hint"]) return DirectInputChecks.Run(browser: true, hint: true);
            if (args is ["--copy-picture"]) return DirectInputChecks.CopyPicture();
            if (args is ["--copy-pad"]) return DirectInputChecks.CopyPad();
            if (args is ["--paste-pad"]) return DirectInputChecks.Pad();
            if (args is ["--package", var package]) return PackagedApp.Run(package);
            if (args is ["--vault"]) return TestVault();
            output = Path.GetFullPath(args.Length > 0 ? args[0] : "artifacts");
            Directory.CreateDirectory(output);
            var store = new LibraryStore(Path.Combine(output, "runs", Guid.NewGuid().ToString("N")));
            TestModel();
            TestFiles(store);
            TestAutostart();
            TestUpdates();
            TestRendering(store);
            Console.WriteLine($"Passed {total} checks");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Check(bool success, string name)
    {
        if (!success) throw new InvalidOperationException(name);
        Console.WriteLine($"PASS  {name}");
        total++;
    }

    private static void Reject(Action action, string name)
    {
        try { action(); }
        catch (Exception e) when (LibraryStore.IsFileError(e)) { Check(true, name); return; }
        throw new InvalidOperationException("Accepted invalid input: " + name);
    }

    private static void TestModel()
    {
        var starter = Library.Starter();
        starter.Validate();
        Check(starter.Items.Count == 9 && starter.Items.All(i => i.Example), "Starter data");
        Check(starter.Filter("фразы", false, "пРиВеТ ДЕНЬ").Count == 1, "Multiple terms, title and body, Cyrillic");
        Check(starter.Filter(null, false, "символы →").Count == 1, "Group and content search");
        Check(starter.Filter("Шаблоны", false, "приветствие").Count == 0, "Group isolation");
        Check(SearchText.SwapLayout("Ghbdtn") == "привет" && SearchText.SwapLayout("пше ыефегы") == "git status" &&
            SearchText.SwapLayout("123 → 💬") == "123 → 💬", "Convert a query between keyboard layouts");
        Check(starter.Filter(null, false, "ghbdtn").Single() == starter.Items[1] &&
            starter.Filter(null, false, "CGFCB<J").Single() == starter.Items[4], "Find Russian text typed on the English layout");
        Check(Samples.Create(UiLanguage.English).Filter(null, false, "пкууештп").Single().Title == "Greeting",
            "Find English text typed on the Russian layout");
        Check(starter.Filter("Шаблоны", false, "ghbdtn").Count == 0, "Layout correction stays inside the selected folder");
        var literal = new Clip(Guid.NewGuid(), "Опечатка", "ghbdtn", "Прочее");
        Check(starter.Upsert(literal).Filter(null, false, "ghbdtn").Single() == literal, "Literal matches take precedence over layout correction");
        var yo = new Clip(Guid.NewGuid(), "Отчёт", "Ещё раз", "Учёба");
        Check(new[] { "отчет", "ОТЧЁТ", "еще", "ещё", "учеба", "jnx`n" }.All(q => starter.Upsert(yo).Filter(null, false, q).Contains(yo)),
            "Treat Е and Ё as the same letter");
        Check(starter.NormalizeGroup(" фРаЗы  ") == "Фразы", "Consistent group names");
        var old = new Clip(Guid.NewGuid(), "Состояние Git", "git status --short --branch", "Команды", true, true);
        var own = old with { Id = Guid.NewGuid(), Example = false };
        var changed = old with { Id = Guid.NewGuid(), Body = "Свой текст" };
        var migrated = Samples.Localize(new Library { Items = [own, old, changed] }, UiLanguage.Russian);
        Check(migrated.Items[0] == own && migrated.Items[1].Title == "Дата" && migrated.Items[1].Pinned &&
            migrated.Items[1].Id == old.Id && migrated.Items[2] == (changed with { Example = false }), "Migrate only exact built-in samples");
        Check(ReferenceEquals(migrated, Samples.Localize(migrated, UiLanguage.Russian)), "Migration is idempotent");
        var localized = Samples.Localize(migrated, UiLanguage.English);
        Check(localized.Items[0] == own && localized.Items[1].Title == "Date" && localized.Items[2].Body == changed.Body,
            "Language switch preserves all user content");
        var clip = new Clip(Guid.NewGuid(), "Тест", "  значение 💬 \r\nстрока 2\r\n", "Прочее", true);
        var library = starter.Upsert(clip);
        Check(library.Filter(null, true, "").Single() == clip, "Favorites");
        Check(library.Upsert(clip with { Body = "123" }).Items.Count == 10, "Edit retains ID");
        Check(library.Without(clip.Id).Items.SequenceEqual(starter.Items), "Delete and preserve order");
        var fewer = library with { Items = [library.Items[1], ..library.Items.Skip(4)] };
        Check(fewer.Restore([(0, library.Items[0]), (2, library.Items[2]), (3, library.Items[3])]).Items.SequenceEqual(library.Items), "Restore deleted entries to their places");
        Check(library.Restore([(0, clip)]).Items.SequenceEqual(library.Items) && new Library().Restore([(7, clip)]).Items.Single() == clip,
            "Restoring never duplicates an entry and tolerates a shorter list");
        Check(library.Move(clip, library.Items[2]) == library, "Fixed boundary between pinned and ordinary items");
        Check(library.Move(library.Items[2], library.Items[1]).Items[1] == library.Items[2], "Reorder");
        Check(starter.Merge(library).Items.Count == 10 && library.Merge(starter).Items.Count == 10, "Merge without duplicates");
        var conflict = starter.Upsert(starter.Items[0] with { Body = "other" });
        var merged = starter.Merge(conflict);
        merged.Validate();
        Check(merged.Items.Count == 10 && merged.Items.Last().Id != starter.Items[0].Id, "ID collision preserves both texts");
        Check(Shortcut.Default.IsValid && Shortcut.Default.ToString() == "Alt + S", "Default shortcut");
        Check(!new Shortcut(ModifierKeys.Control, Key.V).IsValid && !new Shortcut(ModifierKeys.Control, Key.C).IsValid, "Preserve normal copy and paste");
        Check(!new Shortcut(ModifierKeys.Shift, Key.B).IsValid && !new Shortcut(ModifierKeys.Alt, Key.F12).IsValid, "Invalid shortcuts");
        Check(new Shortcut(ModifierKeys.Control | ModifierKeys.Shift, Key.D8).ToString() == "Ctrl + Shift + 8", "Numeric shortcut");
        Check(Clip.SuggestTitle("   hello\nworld") == "hello", "Default title");
        Check(Clip.SuggestTitle(new string('x', 71) + "📥").Length == 71, "No split surrogate pairs");
        Check(Clip.CanPaste("git status") && Clip.CanPaste("Привет!"), "Plain single-line paste");
        Check(starter.DirectInput && starter.Items.All(i => Insertion.CanType(i.Body)), "All starter texts use direct input");
        Check(Insertion.CanType("ёжик 😀 <>{}%") && Insertion.CanType(new string('Я', 512)) &&
              !Insertion.CanType(new string('Я', 513)), "Unicode, punctuation and direct input boundary");
        Check(new[] { "\r", "\n", "\t", "\u001b", "\0", "\u2028", "\u2029" }.All(s => !Insertion.CanType("a" + s + "b")), "No control characters sent as keystrokes");
        var stamp = new WindowsClipboard.Stamp(10, 71);
        Check(stamp.Matches(10, 71) && !stamp.Matches(11, 71) && !stamp.Matches(10, 72)
            && !new WindowsClipboard.Stamp(10, 0).Matches(10, 0), "Check owner and completed clipboard version");
        Check(new[] { "\r", "\n", "\t", "\u001b", "\0", "\u2028", "\u2029" }.All(s => !Clip.CanPaste("a" + s + "b")), "No automatic paste of control characters");
        Reject(() => (clip with { Body = "\0" }).Validate(), "Reject embedded null");
        Reject(() => (clip with { Body = new string('a', 64001) }).Validate(), "Reject oversized text");
        Reject(() => (library with { Items = [clip, clip] }).Validate(), "Reject duplicate IDs");
        Reject(() => (library with { Version = 12 }).Validate(), "Reject unsupported schema");
    }

    private static void TestFiles(LibraryStore store)
    {
        var en = new LibraryStore(Path.Combine(store.Folder, "english"));
        Check(en.Load(out _, UiLanguage.English).Items[0].Title == "Date" && en.Load(out _).Language == UiLanguage.English,
            "English first launch and saved language take precedence");
        var mixed = new LibraryStore(Path.Combine(store.Folder, "mixed"));
        Directory.CreateDirectory(mixed.Folder);
        var custom = new Clip(Guid.NewGuid(), "Оставить", "текст", "Моя папка");
        var legacy = new Library
        {
            Shortcut = new Shortcut(ModifierKeys.Alt, Key.S), Layout = MenuLayout.Map,
            Items = [new Clip(Guid.NewGuid(), "Настройки сети", "ipconfig /all", "Команды", Example: true), custom]
        };
        mixed.Save(legacy);
        var upgraded = mixed.Load(out _);
        Check(upgraded.Items[0].Title == "Время" && upgraded.Items[1] == custom && upgraded.Layout == legacy.Layout &&
            upgraded.Shortcut == legacy.Shortcut && LibraryStore.Read(mixed.Backup).Items.SequenceEqual(legacy.Items),
            "Preserve personal entries, layout, shortcut and backup when replacing old examples");
        var initial = store.Load(out var warning);
        Check(warning == null && File.Exists(store.FileName), "Create library");
        var mine = new Clip(Guid.NewGuid(), "Unicode", " \t🎧 Привет!  \r\n世界\r\n", "Группа");
        var first = initial.Upsert(mine);
        store.Save(first);
        Check(store.Load(out _).Items.First() == mine, "Unicode and whitespace roundtrip");
        Check(LibraryStore.Read(store.Backup).Items.SequenceEqual(initial.Items), "First backup");
        store.Save(first with { ExcludeFromHistory = false, DirectInput = false });
        Check(!store.Load(out _).ExcludeFromHistory && LibraryStore.Read(store.Backup).ExcludeFromHistory, "Rotate backups and preferences");
        Check(!store.Load(out _).DirectInput && LibraryStore.Read(store.Backup).DirectInput, "Direct input preference persists");
        var path = Path.Combine(store.Folder, "тест.json");
        store.Export(path, first);
        Check(LibraryStore.Read(path).Items.SequenceEqual(first.Items), "Export and reimport");
        Reject(() => store.Export(store.FileName, initial), "Reject export to live file");
        Reject(() => store.Save(first with { Items = [mine, mine] }), "Invalid save does not replace library");
        Check(store.Load(out _).Items.First() == mine, "Live data unchanged");
        File.WriteAllText(store.FileName, "{");
        Check(store.Load(out warning).Items.SequenceEqual(first.Items) && warning != null, "Recover a corrupt library");
        Check(Directory.GetFiles(store.Folder, "*.damaged").Length == 1, "Keep damaged source");
        File.WriteAllText(path, "{}");
        Reject(() => LibraryStore.Read(path), "Reject missing schema");
        File.WriteAllText(store.FileName, "invalid");
        File.WriteAllText(store.Backup, "invalid");
        Reject(() => store.Load(out _), "Do not overwrite two broken copies");
        Check(File.ReadAllText(store.FileName) == "invalid", "Files kept for manual recovery");
        store.Save(first);
    }

    // Uses a disposable key. The real Run key is never written by tests.
    private static void TestAutostart()
    {
        string root = @"Software\CBSharp.Tests." + Guid.NewGuid().ToString("N");
        const string approvedKey = @"\Explorer\StartupApproved\Run";
        try
        {
            var first = new Autostart(@"C:\My Apps\CB\CBSharp.exe", root);
            var other = new Autostart(@"D:\CBSharp.exe", root);
            object? Entry() { using var run = Registry.CurrentUser.OpenSubKey(root + @"\Run"); return run?.GetValue("CBSharp"); }
            Check(!first.Enabled && first.Set(false) && Entry() == null, "Autostart is off until it is requested");
            Check(first.Set(true) && first.Enabled && (string)Entry()! == "\"C:\\My Apps\\CB\\CBSharp.exe\" --autostart", "Autostart entry quotes a path with spaces");
            Check(!other.Enabled && other.Set(false) && first.Enabled, "Another copy does not remove the entry");
            Check(other.Set(true) && other.Enabled && !first.Enabled, "The copy that was chosen last starts with Windows");
            using (var approved = Registry.CurrentUser.CreateSubKey(root + approvedKey))
            {
                approved.SetValue("CBSharp", new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
                Check(!other.Enabled, "Disabled in Task Manager shows as off");
                Check(other.Set(true) && other.Enabled && approved.GetValue("CBSharp") == null, "Turn it back on from CB#");
                approved.SetValue("CBSharp", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
                Check(other.Enabled, "Enabled in Task Manager shows as on");
            }
            Check(other.Set(false) && !other.Enabled && Entry() == null, "Turning autostart off removes the entry");
            var tooLong = new Autostart(@"C:\" + new string('x', 260) + ".exe", root);
            Check(!tooLong.Set(true) && Entry() == null, "Report a path that Windows would not start");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, false); }
    }

    private static void TestRendering(LibraryStore store)
    {
        var app = new App();
        app.InitializeComponent();
        var library = Library.Starter();
        var window = new MainWindow(library, store);
        TestQuickAdd(library);
        Check(window.Icon is BitmapFrame { Decoder: IconBitmapDecoder icon } &&
            icon.Frames.All(f => f.PixelWidth == f.PixelHeight) &&
            icon.Frames.Select(f => f.PixelWidth).Order().SequenceEqual(new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 }),
            "Window and tray share a multi-resolution icon including native notification sizes");
        foreach (var face in new[] { Lettering.All[0].Normal, Lettering.All[0].Number, Lettering.All[0].Strong })
        {
            Check(face.TryGetGlyphTypeface(out var type) && type.FamilyNames.Values.Any(n => n.StartsWith("Onest")) &&
                type.CharacterToGlyphMap.ContainsKey('Я'), "Bundled Onest Latin and Cyrillic " + face.Weight);
        }
        var circle = new WheelWindow(() => library);
        var dial = circle.Dial;
        dial.ToolsEnabled = true;
        dial.Reset(library);
        Check(dial.Used == 3 && dial.Model.Folder(0) && dial.Item(0) == null, "Default groups are three folders");
        Render(circle, "Folders");
        for (int b = 0; b < 3; b++)
        {
            dial.Expand(b);
            Check(dial.Model.Children(b) == 3, "Three entries in folder " + b);
            for (int i = 0; i < 3; i++)
            {
                int hit = dial.Hit(Wheel.Polar(dial.ChildAngle(i), 217));
                Check(hit == MenuModel.Leaf(b, i) && dial.Item(hit) == library.Items[3 * i + b], "Arc entry " + hit);
            }
            Render(circle, "Branch" + b);
        }
        dial.Expand(0);
        dial.Select(MenuModel.Leaf(0, 1));
        Render(circle, "Active");
        // Capture the same picker control as the app, with only built-in sample data.
        var preview = new Wheel { ToolsEnabled = true };
        preview.Reset(library);
        preview.Expand(1);
        preview.Select(MenuModel.Leaf(1, 0));
        var stage = new Canvas { ClipToBounds = true };
        Canvas.SetLeft(preview, -85);
        Canvas.SetTop(preview, -85);
        stage.Children.Add(preview);
        RenderView(stage, "QuickPaste", new Size(506, 506));
        dial.Collapse();
        Check(dial.Item(MenuModel.Leaf(0, 1)) == null, "Closed branches cannot insert stale entries");
        dial.Reset(library with { Layout = MenuLayout.Map });
        Render(circle, "Map");
        Check(dial.IsMap && dial.Hit(dial.FolderPosition(0)) == 0, "Map folder hit");
        for (int b = 0; b < 3; b++)
            for (int i = 0; i < 3; i++)
                Check(dial.Item(dial.Hit(dial.CommandPosition(b, i))) == library.Items[3 * i + b], "Map leaf " + b + "/" + i);
        dial.Expand(1);
        dial.Select(MenuModel.Leaf(1, 0));
        Render(circle, "MapHover");
        dial.Reset(library with { Layout = MenuLayout.Direct });
        Check(dial.Pages == 2 && dial.Used == 6, "Six positions on first circle");
        Check(Enumerable.Range(0, 6).All(i => dial.Hit(Wheel.Polar(i * 60, 104)) == i), "All sector centers");
        Check(Enumerable.Range(0, 6).All(i => new[] { -29.8, 29.8 }.All(angle =>
            new[] { 64, 117, 167 }.All(r => dial.Hit(Wheel.Polar(i * 60 + angle, r)) == i))), "Both edges of all sectors");
        Check(dial.Hit(new Point(Wheel.Center, Wheel.Center)) == MenuModel.Manage, "Hub opens library");
        Check(dial.Hit(new Point(1, 1)) == MenuModel.None, "Ignore corners");
        Check(dial.Hit(new Point(Wheel.Center - 35, Wheel.Center + 24)) == MenuModel.Previous &&
              dial.Hit(new Point(Wheel.Center + 35, Wheel.Center + 24)) == MenuModel.Next, "Paging in the hub");
        Render(circle, "Wheel");
        dial.Select(1);
        Render(circle, "Hover");
        dial.Turn(1);
        Check(dial.Used == 3 && dial.Item(0) == library.Items[6] && dial.Item(4) == null, "Last partial circle");
        Render(circle, "Last");
        dial.Turn(1);
        Check(dial.Page == 0, "Cyclic paging");
        var directData = library with { Layout = MenuLayout.Direct };
        dial.Reset(directData);
        dial.Turn(1);
        Render(circle, "PageTwo");
        dial.Reset(directData);
        Render(circle, "Reopen");
        Check(File.ReadAllBytes(Path.Combine(output, "Reopen.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(output, "Wheel.png"))),
            "Reopening after paging restores first page drawings");
        dial.Reset(directData.Upsert(directData.Items[0] with { Title = "Новое название" }));
        Render(circle, "Updated");
        Check(!File.ReadAllBytes(Path.Combine(output, "Updated.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(output, "Reopen.png"))),
            "Editing an entry invalidates the displayed drawing");
        dial.Reset(directData);
        dial.Step(-1);
        Check(dial.Hot == 5, "Keyboard navigation rotates backwards");
        dial.Reset(library, "время");
        Check(dial.Used == 1 && dial.Hot == 0 && dial.Item(0) == library.Items[3], "Instant search in circle");
        dial.Reset(library, "dhtvz");
        Check(dial.Used == 1 && dial.Hot == 0 && dial.Item(0) == library.Items[3], "Circle search corrects the keyboard layout");
        dial.Reset(library, "время");
        Render(circle, "Search");
        dial.Reset(library, "— no result —");
        Check(dial.Used == 0 && dial.Item(0) == null, "No stale results");
        Check(Insertion.PlainParagraphs("abc\r\nабв") && !Insertion.PlainParagraphs("bad\x1b"), "Safe paragraphs");
        var many = Enumerable.Range(1, 21).Select(i => new Clip(Guid.NewGuid(), "Очень длинная строка " + i,
            "Небольшой текст записи " + i, "Моя очень длинная группа " + i)).ToList();
        dial.Reset(new Library { Items = many });
        Render(circle, "Long");
        dial.Reset(new Library { Items = many.Select(c => c with { Group = "Сценарии" }).ToList() });
        dial.Expand(0);
        Check(dial.Model.ChildPages(0) == 4 && dial.Model.Children(0) == 6, "One folder has four pages");
        Render(circle, "SixChildren");
        dial.Turn(-1);
        Check(dial.Model.Children(0) == 3 && dial.Item(dial.Model.Number(2))?.Id == many[20].Id, "Last item of a large folder");
        dial.Reset(new Library { Items = [library.Items[0] with { Pinned = true }, ..library.Items.Skip(1)] });
        Check(dial.Used == 4 && dial.Item(0)?.Id == library.Items[0].Id && dial.Model.Children(1) == 2, "Mix pinned and folders without duplicates");
        Render(circle, "Hybrid");
        Library Pins(int count) => new() { Items = [..Enumerable.Range(1, count).Select(i => new Clip(Guid.NewGuid(), "Закреплённая " + i, "p" + i, "Фразы", true)),
            ..Enumerable.Range(1, 8).Select(i => new Clip(Guid.NewGuid(), "Запись " + i, "f" + i, "Папка " + i))] };
        dial.Reset(Pins(5));
        Check(Enumerable.Range(0, 5).All(i => dial.Item(i)?.Pinned == true) && dial.Model.Folder(5), "Up to five pinned entries stay on the first page");
        var crowded = Pins(300);
        dial.Reset(crowded);
        Check(Enumerable.Range(0, 6).All(dial.Model.Folder) && dial.Model.Node(0)!.Children.Count == 300, "Many pinned entries share a folder and do not push the others away");
        Render(circle, "ManyPinned");
        dial.Reveal(crowded.Items[100].Id);
        Check(dial.Active == 0 && dial.Item(dial.Hot) == crowded.Items[100], "Reveal an entry inside a long folder");
        dial.Reveal(crowded.Items[^1].Id);
        Check(dial.Page == 1 && dial.Item(dial.Hot) == crowded.Items[^1], "Reveal an entry on another page");
        dial.Reset(crowded with { Items = crowded.Items.Take(300).ToList() });
        Check(dial.Item(0)?.Pinned == true, "Without folders pinned entries stay on the wheel");
        dial.Reset(new Library { Items = Enumerable.Range(1, Library.MaxClips).Select(i => new Clip(Guid.NewGuid(), "Запись " + i, "f" + i, "Папка " + i)).ToList() });
        dial.Turn(-1);
        Check(dial.Pages == 1667 && dial.Used == 4, "Ten thousand folders remain reachable");
        Render(circle, "ManyFolders");
        Render(window, "Editor");
        Click(window.AppearanceToggle);
        Render(window, "Appearance");
        Check(window.AppearanceView.Visibility == Visibility.Visible && window.PaletteChoices.Children.Count == 6, "Six palettes in editor");
        var tray = new TrayPanel(window);
        Render(tray, "Tray");
        var folder = new FolderPicker(library, library.Items[0].Group, false, false);
        RenderView(folder, "FolderPicker", new Size(310, 167));
        Check(folder.Options.Items.Count == 3 && folder.Options.SelectedIndex == 0, "Current folder highlighted");
        var filter = new FolderPicker(library, null, false, true);
        RenderView(filter, "Filter", new Size(264, 198));
        Check(filter.Options.Items.Count == 5 && filter.Options.SelectedIndex == 0, "Folder filter with all and pinned");
        var searchable = new FolderPicker(new Library { Items = many }, null, false, false);
        searchable.Find.Text = "группа 17";
        Check(searchable.Options.Items.Count == 1, "Search long folder list");
        foreach (var palette in ColorSet.All.Select(c => c.Key))
        {
            Click((Button)window.PaletteChoices.Children[(int)palette]);
            Check(window.Data.Palette == palette, "Select palette " + palette);
            dial.Reset(window.Data);
            dial.Expand(1);
            Render(circle, "Palette" + palette);
        }
        Check(store.Load(out _).Palette == Palette.Paper, "Persist palette");
        TestPalette(window, store, circle, tray);
        Click(window.MonoFont);
        Click(window.EnglishMode);
        Check(window.Data.Language == UiLanguage.English && window.Data.Items[1].Title == "Greeting" &&
            store.Load(out _).Font == DialFont.Mono, "Language and font persist");
        Render(window, "AppearanceEN");
        Render(new PaletteWindow(window, window.Data), "PaletteEditorEN");
        tray.Refresh();
        Render(tray, "TrayEN");
        Check(window.Title.Contains("Entries") && tray.Map.Content.ToString() == "Map", "Localized window and tray");
        Click(window.OnestFont);
        window.ChangePalette(Palette.Iris);
        Click(window.AppearanceToggle);
        Render(window, "EditorEN");
        dial.Reset(window.Data with { Layout = MenuLayout.Map });
        Render(circle, "MapEN");
        Check(!store.IsNew && new LibraryStore(Path.Combine(output, "runs", Guid.NewGuid().ToString("N"))).IsNew, "Tell a new user from an existing one");
        window.MarkVersionSeen();
        Check(store.Load(out _).SeenVersion == Updater.Current.ToString(), "The list of changes is shown once per version");
        TestUpdateMenu(window, tray);
        TestHelp(window, "EN");
        Click(window.LanguageToggle);
        Check(window.Data.Language == UiLanguage.Russian && window.Data.Items.SequenceEqual(library.Items),
            "Language switch returns original samples and IDs");
        TestHelp(window, "");
        dial.Reset(window.Data);
        dial.Replacing = true;
        Check(dial.HintSide == -1, "The Ctrl hint is above the wheel");
        Render(circle, "ReplaceHint");
        dial.Expand(0);
        Check(dial.HintSide == 1, "A folder opened at the top moves the hint below");
        dial.Expand(1);
        Check(dial.HintSide == -1, "A folder opened at the side leaves it above");
        dial.Prompt = "?";
        Check(dial.HintSide == 0, "No hint while choosing an entry to update");
        dial.Prompt = null;
        dial.Replacing = false;
        Check(dial.HintSide == 0, "No hint without selected text");
        window.BodyField.Text = "Незавершённый текст";
        Click(window.AppearanceToggle);
        Click(window.EnglishMode);
        Click(window.RussianMode);
        Click(window.AppearanceToggle);
        Check(window.BodyField.Text == "Незавершённый текст", "Uncommitted text survives styling and language changes");
        window.BodyField.Text = library.Items[0].Body;
        Click(window.MapMode);
        Check(store.Load(out _).Layout == MenuLayout.Map, "Persist map layout");
        Click(window.FolderMode);
        Check(window.Entries.Items.Count == 9, "Library shows all entries");
        Check(window.BodyField.ActualHeight > 160, "Room for multi-line entry");
        window.Search.Text = "сеть 123";
        Check(window.Empty.Visibility == Visibility.Visible, "No results state");
        window.Search.Text = "время";
        Check(window.Entries.Items.Count == 1, "Live filter");
        window.Search.Clear();
        window.Entries.SelectedIndex = 1;
        Check(window.NameField.Text == library.Items[1].Title, "Selected entry in the editor");
        window.PinField.IsChecked = true;
        Click(window.SaveCardButton);
        Check(store.Load(out _).Items[1].Pinned, "Star persists");
        dial.Reset(window.Data);
        Check(dial.Item(0) == window.Data.Items[1], "Changes immediately reach circle");
        window.Startup = new Autostart(root: @"Software\CBSharp.Tests.None");
        window.ShowPreferences();
        Check(window.StorageHint.Text == store.FileName, "Settings display the active library path");
        // Keep screenshots reproducible without publishing a developer's user profile path.
        window.StorageHint.Text = @"C:\CBSharp\Data\library.json";
        Render(window, "Settings");
        Check(window.Preferences.Visibility == Visibility.Visible && window.KeyField.Text == Shortcut.Default.ToString(), "Settings rendered offscreen");
        double bottom = window.ImportButton.TranslatePoint(new Point(0, window.ImportButton.ActualHeight), window.Preferences).Y;
        double edge = window.SaveSettingsButton.TranslatePoint(new Point(0, -12), window.Preferences).Y;
        Check(bottom <= edge && window.ExportButton.ActualWidth > 0, "Import and export are visible without scrolling");
        var multi = new MainWindow(new Library { Items = many }, store);
        Click(multi.NewButton);
        Check(multi.EditView.Visibility == Visibility.Visible && multi.DeleteButton.Visibility == Visibility.Collapsed, "New card editor");
        Click(multi.SaveCardButton);
        Check(multi.EditView.Visibility == Visibility.Visible && multi.Message.Visibility == Visibility.Visible, "Blank card rejected");
        multi.BodyField.Text = "  первая строка\r\nвторая строка  ";
        multi.GroupField.Text = " Новая группа ";
        Click(multi.SaveCardButton);
        var saved = store.Load(out _).Items.First();
        Check(saved.Title == "первая строка" && saved.Body == "  первая строка\r\nвторая строка  " &&
            saved.Group == "Новая группа", "Editor save preserves whitespace, derives title and creates group");
        Check(multi.Entries.SelectedIndex == 0 && multi.Entries.Items.Count == 22, "Jump to saved entry");
        Click(multi.Lower);
        Check(multi.Entries.SelectedIndex == 1 && multi.Data.Items[1] == saved, "Sidebar reordering");
    }

    private static void TestPalette(MainWindow editor, LibraryStore store, WheelWindow circle, TrayPanel tray)
    {
        var picker = new PaletteWindow(editor, editor.Data);
        Render(picker, "PaletteEditorLight");
        Check(picker.Draft.Face == "#FFFFFF" && picker.Hex.Text == "#6552C2", "Edit a copy of the active preset");
        picker.Hex.Text = "ffzz11";
        Check(!picker.ApplyButton.IsEnabled && picker.Draft[0] == "#6552C2", "Incomplete color cannot be applied");
        picker.Hex.Text = "ff9900";
        Check(picker.ApplyButton.IsEnabled && picker.Draft[0] == "#FF9900", "Accept lower case HEX without hash");
        picker.Pick(picker.HuePad, new Point(picker.HuePad.ActualWidth / 3, 0));
        picker.Pick(picker.ColorPad, new Point(picker.ColorPad.ActualWidth, 0));
        Check(picker.Draft[0] == "#00FF00", "Hue and saturation pointer positions");
        picker.Pick(picker.ColorPad, new Point(4000, 4000));
        Check(picker.Draft[0] == "#000000", "Drag outside color pad is clamped");
        Click(picker.ResetButton);
        Check(picker.Draft[0] == "#6552C2" && !picker.ResetButton.IsEnabled, "Reset a palette draft");
        Click(picker.FaceButton);
        picker.Hex.Text = "#202630";
        Click(picker.CoreButton);
        picker.Hex.Text = "#E9F1FF";
        Click(picker.BorderButton);
        picker.Hex.Text = "#4D5663";
        string[] accents = ["#5CE6BB", "#92C4FF", "#B6A1FF", "#FFABC6", "#F8B477", "#FCDF95"];
        for (int i = 5; i >= 0; i--)
        {
            Click((Button)picker.AccentRow.Children[i]);
            picker.Hex.Text = accents[i];
        }
        Render(picker, "PaletteEditor");
        Check(picker.Draft.Accents.SequenceEqual(accents) && store.Load(out _).Custom == null &&
            editor.Data.Palette == Palette.Paper, "Preview edits are isolated from disk and editor");
        editor.ChangePalette(Palette.Custom, picker.Draft);
        var data = store.Load(out _);
        var custom = data.Custom!;
        Check(data.Palette == Palette.Custom && custom.Accents.SequenceEqual(accents) && custom.Core == "#E9F1FF"
            && custom.Face == "#202630" && custom.Border == "#4D5663", "Persist six accents, surface, center and outline");
        Check(editor.PaletteChoices.Children.Count == 7, "Custom palette joins presets");
        Render(editor, "AppearanceCustom");
        tray.Refresh();
        Render(tray, "TrayCustom");
        var dial = circle.Dial;
        dial.Reset(data with { Layout = MenuLayout.Direct });
        Check(Enumerable.Range(0, 6).All(i => dial.Model.Node(i)!.Color == i), "Six independent colors in direct mode even with repeating groups");
        dial.Turn(1);
        Check(dial.Model.Node(0)!.Color == 0, "Direct mode preserves sector order on the next page");
        dial.Reset(data);
        dial.Expand(1);
        Render(circle, "PaletteCustom");
        dial.Reset(data with { Layout = MenuLayout.Map });
        dial.Select(MenuModel.Leaf(2, 1));
        Render(circle, "MapCustom");
        var dark = custom.Change(0, "#000000").Change(1, "#FFFFFF").Change(CustomPalette.Center, "#202630");
        var colors = ColorSet.Get(Palette.Custom, dark);
        Check(colors.OnAccent[0] == Brushes.White && colors.OnAccent[1] == Brushes.Black &&
            PaletteContrast.Ratio(colors.Marks[0], colors.Face) >= 4.5, "Opposite accents and low contrast markers");
        Check(Enumerable.Range(0, 256).All(i => {
            var gray = new SolidColorBrush(Color.FromRgb((byte)i, (byte)i, (byte)i));
            return PaletteContrast.Ratio(gray, PaletteContrast.Text(gray)) >= 4.5;
        }), "Label contrast on all 256 gray tones");
        editor.ChangePalette(Palette.Custom, dark);
        dial.Reset(editor.Data);
        dial.Select(0);
        Render(circle, "PaletteRecolored");
        Check(dial.Scheme.Source == dark && ((SolidColorBrush)dial.Scheme.Core).Color == Color.FromRgb(32,38,48),
            "Refresh brushes when editing the active custom palette");
        Check(store.Load(out _).Custom![0] == "#000000" && picker.Draft[0] == "#5CE6BB", "Edit active custom palette without mutating earlier colors");
        editor.ChangePalette(Palette.Paper);
        Click((Button)editor.PaletteChoices.Children[6]);
        Check(editor.Data.Custom![0] == "#000000" && editor.Data.Palette == Palette.Custom, "Reselect saved colors after switching to a preset");
        editor.ChangePalette(Palette.Paper);
        Reject(() => (data with { Custom = null }).Validate(), "Missing custom colors");
        Reject(() => (data with { Custom = dark with { Accents = ["#00FF00"] } }).Validate(), "Wrong accent count");
        Reject(() => (data with { Custom = dark with { Core = "transparent" } }).Validate(), "Reject named or transparent colors");
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Render(Window window, string name)
    {
        var content = (FrameworkElement)window.Content;
        Size size = window is WheelWindow w ? new Size(w.Dial.Width, w.Dial.Height)
            : window is TrayPanel or PaletteWindow ? new Size(window.Width, window.Height) : new Size(window.Width - 16, window.Height - 39);
        RenderView(content, name, size);
    }

    private static void RenderView(FrameworkElement content, string name, Size size)
    {
        content.Measure(size);
        content.Arrange(new Rect(size));
        content.UpdateLayout();
        var image = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(output, name + ".png"));
        png.Save(stream);
    }
}
