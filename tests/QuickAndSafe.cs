using System;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CBSharp.Tests;

internal static partial class Program
{
    private static void Fit(Window window, string name)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(window.Width, double.PositiveInfinity));
        RenderView(content, name, new Size(window.Width, Math.Ceiling(content.DesiredSize.Height)));
    }

    private static void TestQuickAdd(Library sample)
    {
        var store = new LibraryStore(Path.Combine(output, "runs", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(store.Folder);
        store.Save(sample);
        var editor = new MainWindow(sample, store);
        editor.BodyField.Text = "Черновик";
        var window = new WheelWindow(() => editor.Data) { SaveSelection = editor.SaveSelection };
        var dial = window.Dial;
        dial.ToolsEnabled = true;
        dial.Reset(sample);
        Check(dial.Hit(new Point(260, 280)) == MenuModel.CaptureSelection &&
            dial.Hit(new Point(320, 280)) == MenuModel.Safe && dial.Hit(new Point(290, 290)) == MenuModel.Manage, "Hub tools and editor do not overlap");
        Check(SelectionReader.Validate("  ").State == SelectionReader.Status.Empty &&
            SelectionReader.Validate(new string('x', 64001)).State == SelectionReader.Status.TooLong, "Reject empty and oversized selection");
        Check(!SelectionReader.FreshCopy(9,9,10,10) && !SelectionReader.FreshCopy(9,10,12,10) &&
            SelectionReader.FreshCopy(9,10,10,10), "Never save stale clipboard data");
        var selected = SelectionReader.Validate("Горячая клавиша");
        dial.Selected = true;
        dial.Width = dial.Height = Wheel.Size;
        RenderView(dial, "SelectedHub", new Size(Wheel.Size, Wheel.Size));
        dial.Expand(1);
        dial.Select(MenuModel.Leaf(1, 0));
        RenderView(dial, "SelectedEntry", new Size(Wheel.Size, Wheel.Size));
        dial.Collapse();
        window.AttachQuick(selected, false);
        RenderView((FrameworkElement)window.Content, "SaveSelection", new Size(956,580));
        var quick = window.Quick!;
        Check(quick.TitleField.Text.Length == 0 && quick.Folders.Children.Count == 3, "No plaintext preview before choosing a storage destination");
        quick.Filter.Text = "Моя папка";
        Check(((Button)quick.Folders.Children[0]).Tag.ToString() == "Моя папка", "Create a folder in one step");
        quick.Pinned.IsChecked = true;
        Click((Button)quick.Folders.Children[0]);
        var added = store.Load(out _);
        Check(added.Items.Count == 10 && added.Items[0].Body == selected.Text && added.Items[0].Title == selected.Text && added.Items[0].Group == "Моя папка" &&
            added.Items[0].Pinned && editor.BodyField.Text == "Черновик", "Saving preserves selected text and open editor draft");
        var second = new QuickSave(added, selected.Text!, editor.SaveSelection);
        Check(((Button)second.Folders.Children[0]).Tag.ToString() == "Моя папка", "Recent folder is first");
        Click((Button)second.Folders.Children[0]);
        Check(store.Load(out _).Items.Count == 10 &&
            second.Warning.Visibility == Visibility.Visible, "Do not duplicate the same text in a folder");
        var full = new Library { Items = Enumerable.Range(1, Library.MaxClips).Select(i => new Clip(Guid.NewGuid(), "Запись " + i, "f" + i, "Папка " + i)).ToList() };
        var crowded = new QuickSave(full, "demo", item => { try { full.Upsert(item).Validate(); return null; } catch (InvalidDataException ex) { return ex.Message; } });
        RenderView(crowded, "SaveManyFolders", new Size(376, 460));
        Check(crowded.Folders.Children.Count is >= 40 and < 200, "Thousands of folders do not create thousands of rows");
        crowded.Filter.Text = "Папка 9999";
        Check(crowded.Folders.Children.Count == 1 && ((Button)crowded.Folders.Children[0]).Tag.ToString() == "Папка 9999", "Search reaches a folder that has no row yet");
        crowded.SaveIn("Папка 1");
        Check(crowded.Warning.Visibility == Visibility.Visible && crowded.Warning.Text.Contains("10 000"), "A full library is named as the reason");
        TestQuickEdit(added);
        var pending = new QuickSave(added, "demo", _ => throw new InvalidOperationException("Vault routed to ordinary storage"));
        bool vault = false;
        pending.Finished += choice => vault = choice == QuickSave.Choice.Vault;
        Click(pending.SecretButton);
        Check(vault && store.Load(out _).Items.Count == 10, "Save to vault does not add a regular entry");
        var period = new LifetimeField();
        period.Set(125);
        Check(period.TryRead(out long seconds) && seconds == 125, "Arbitrary duration in seconds");
        period.Set(0);
        Check(period.TryRead(out seconds) && seconds == 0, "Forever option");
        period.Set(60);
        period.Amount.Text = "0";
        Check(!period.TryRead(out _), "Zero cannot accidentally opt into forever");
        dial.Reset(sample with { Layout = MenuLayout.Map });
        Check(dial.Hit(new Point(450,38)) == MenuModel.Safe, "Pass Safe from the map");
        var sandbox = new VaultStore(store.Folder);
        var setup = new VaultWindow(sandbox, 900, false);
        Fit(setup, "SafeSetup");
        Click(setup.PinMode);
        Fit(setup, "SafePin");
        Check(!sandbox.Exists && !sandbox.Faulted && !sandbox.Unlocked, "Preview creates no vault file");
        sandbox.Dispose();
    }

    private static void TestQuickEdit(Library sample)
    {
        var store = new LibraryStore(Directory.CreateDirectory(Path.Combine(output, "runs", Guid.NewGuid().ToString("N"))).FullName);
        store.Save(sample);
        var editor = new MainWindow(sample, store);
        var item = sample.Items[2] with { Title = "Адрес" };
        Check(editor.UpdateEntry(item) == null, "Rename an entry");
        QuickEdit.Choice? result = null;
        QuickEdit Panel(Clip clip, string? body = null)
        {
            var panel = new QuickEdit(clip, editor.UpdateEntry, null, body, null);
            panel.Finished += choice => result = choice;
            return panel;
        }
        var edit = Panel(item);
        Check(!edit.Changed && edit.BodyField.Text == item.Body, "Quick edit shows the saved text");
        edit.BodyField.Text = "Новое значение";
        Check(edit.TitleField.Text == "Адрес" && store.Load(out _).Items[2].Body == item.Body, "Nothing is stored before saving");
        Click(edit.SaveButton);
        var saved = store.Load(out _);
        Check(result == QuickEdit.Choice.Saved && saved.Items.Count == sample.Items.Count && saved.Items[2] == item with { Body = "Новое значение", Example = false },
            "Replace the text and keep the name, folder and position");
        RenderView(new QuickEdit(saved.Items[0], editor.UpdateEntry, null, "Второе значение", "Подставлен выделенный текст. Прежний заменится после сохранения.", true), "ReplaceEntry", new Size(376, 440));
        // A sample, an entry named by the user and an automatic name.
        var dash = Library.Starter().Items.Single(x => x.Body == "—");
        QuickEdit Replace(Clip clip) => new(clip, _ => null, null, "запущена", "note", true);
        Check(Replace(dash).TitleField.Text == "запущена" && Replace(dash with { Title = "запущено", Body = "запущено" }).TitleField.Text == "запущена",
            "A replaced sample does not keep its old name on the wheel");
        var custom = Replace(dash with { Title = "Адрес" });
        Check(custom.TitleField.Text == "Адрес" && custom.RenameButton.Visibility == Visibility.Visible && custom.Note.Text.Contains("останется"), "A name chosen by the user is kept and the panel says so");
        RenderView(custom, "ReplaceNamed", new Size(376, 440));
        Click(custom.RenameButton);
        Check(custom.TitleField.Text == "запущена" && custom.RenameButton.Visibility == Visibility.Collapsed, "One click renames it after the text");
        Check(SelectionReader.Validate("текст\r\n").Text == "текст" && SelectionReader.Validate("а\r\nб\n").Text == "а\r\nб", "Drop only the trailing line break");
        edit = Panel(saved.Items[0], "Второе значение");
        Check(edit.TitleField.Text == "Второе значение", "A name taken from the first line follows the new text");
        edit.BodyField.Text = "  ";
        result = null;
        edit.Save();
        Check(result == null && edit.Warning.Visibility == Visibility.Visible, "An entry cannot become empty");
        editor.PreviewEntry(saved.Items[2]);
        edit = Panel(saved.Items[2], "Третье значение");
        edit.Save();
        Check(editor.BodyField.Text == "Третье значение", "The open editor shows the new text");
        editor.BodyField.Text = "Черновик";
        edit = Panel(editor.Data.Items[2], "Четвёртое значение");
        result = null;
        edit.Save();
        Check(result == null && edit.Warning.Visibility == Visibility.Visible && editor.BodyField.Text == "Черновик" &&
            store.Load(out _).Items[2].Body == "Третье значение", "An unsaved draft in the editor is never overwritten");
        Check(editor.UpdateEntry(item with { Id = Guid.NewGuid() }) != null && editor.Data.Items.Count == sample.Items.Count, "A deleted entry is not created again");
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public override long GetTimestamp() => now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        internal void Advance(int seconds) => now = now.AddSeconds(seconds);
    }

    private static SecureString Fake(string value)
    {
        var text = new SecureString();
        foreach (char c in value) text.AppendChar(c);
        text.MakeReadOnly();
        return text;
    }

    // Wall time can be changed by the user. Elapsed time cannot.
    private sealed class SplitClock : TimeProvider
    {
        private DateTimeOffset wall = DateTimeOffset.UtcNow;
        private long ticks = 1;
        public override DateTimeOffset GetUtcNow() => wall;
        public override long GetTimestamp() => ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        internal void Shift(int seconds) => wall = wall.AddSeconds(seconds);
        internal void Advance(int seconds) { Shift(seconds); ticks += seconds * TimeSpan.TicksPerSecond; }
    }

    private static T Wait<T>(Func<Task<T>> action) => Task.Run(action).GetAwaiter().GetResult();
    private static bool Holds(VaultStore safe, Guid id, byte[] expected)
    {
        bool same = false;
        safe.Use(id, value => same = value.SequenceEqual(expected));
        return same;
    }

    private static void TestVaultRecovery(string directory, byte[] secret)
    {
        using var master = Fake("example passphrase for tests");
        using var incorrect = Fake("example invalid input");
        var clock = new SplitClock();
        var safe = new VaultStore(directory, clock);
        Wait(() => safe.UnlockAsync(master));
        var kept = safe.Save("Постоянная", secret, 0);
        safe.Save("Короткая", secret, 5);
        byte[] Disk() => File.ReadAllBytes(safe.FileName);
        Check(File.ReadAllBytes(safe.Copy).SequenceEqual(Disk()), "Backup copy matches the vault after saving");
        var before = Disk();
        clock.Advance(6);
        using (File.Open(safe.FileName, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            safe.Tick();
            Check(!safe.Faulted && safe.Unlocked && safe.List().Single().Id == kept && Disk().SequenceEqual(before),
                "A busy file does not block the vault and the expired entry is already unavailable");
            bool refused = false;
            try { safe.Save("Новая", secret, 0); }
            catch (Exception ex) when (VaultStore.IsError(ex)) { refused = true; }
            Check(refused && safe.List().Count == 1, "A save that did not reach the disk is reported");
        }
        safe.Tick();
        Check(!Disk().SequenceEqual(before) && File.ReadAllBytes(safe.Copy).SequenceEqual(Disk()), "Pending deletion reaches the vault and its copy");
        safe.Lock();
        using (File.Open(safe.FileName, FileMode.Open, FileAccess.Read, FileShare.Read))
            for (int i = 0; i < 3; i++) Wait(() => safe.UnlockAsync(incorrect));
        Check(safe.Failures == 3 && safe.WaitSeconds == 5, "Failed logins count while the file is busy");
        clock.Shift(86400);
        Check(safe.WaitSeconds == 5, "Moving the clock forward does not skip the pause");
        clock.Shift(-3 * 86400);
        Check(safe.WaitSeconds == 5, "Moving the clock back does not extend the pause");
        safe.Tick();
        safe = new VaultStore(directory, clock);
        Check(safe.Failures == 3 && safe.WaitSeconds == 5, "A pause restored from disk is capped");
        clock.Advance(5);
        Check(Wait(() => safe.UnlockAsync(master)) && Holds(safe, kept, secret), "Unlock after the pause");
        safe.Dispose();
        var bytes = Disk();
        bytes[bytes.Length / 2] ^= 1;
        File.WriteAllBytes(safe.FileName, bytes);
        safe = new VaultStore(directory, clock);
        Check(!safe.Faulted && safe.Restored && Wait(() => safe.UnlockAsync(master)) && Holds(safe, kept, secret) &&
            Directory.GetFiles(directory, "*.damaged").Length == 1, "Restore a damaged vault from its copy and keep the damaged file");
        safe.Dispose();
        File.Delete(safe.FileName);
        safe = new VaultStore(directory, clock);
        Check(safe.Restored && safe.Exists && File.Exists(safe.FileName), "Restore a missing vault from its copy");
        VaultStore opened;
        using (File.Open(safe.FileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            opened = new VaultStore(directory, clock);
            Check(opened.Faulted, "Do not fall back to the copy when the vault is only in use");
        }
        opened.Retry();
        Check(!opened.Faulted && Wait(() => opened.UnlockAsync(master)) && opened.List().Count == 1, "Reopen the vault without a restart");
        opened.SetEraseLimit(5);
        opened.Lock();
        for (int i = 0; i < 5; i++) { Wait(() => opened.UnlockAsync(incorrect)); clock.Advance(20); }
        File.Delete(opened.FileName);
        safe = new VaultStore(directory, clock);
        Check(safe.Emptied && Wait(() => safe.UnlockAsync(master)) && safe.List().Count == 0, "The copy does not bring back erased entries");
        safe.Dispose();
    }

    private static void TestVaultCodes(string directory, byte[] secret)
    {
        foreach (var (code, isPin, expected) in new[] {
            ("12345", true, VaultStore.CodeIssue.Length), ("12a456", true, VaultStore.CodeIssue.Digits), ("111111", true, VaultStore.CodeIssue.Weak),
            ("123456", true, VaultStore.CodeIssue.Weak), ("987654", true, VaultStore.CodeIssue.Weak), ("890123", true, VaultStore.CodeIssue.Weak),
            ("123123", true, VaultStore.CodeIssue.Weak), ("120483", true, VaultStore.CodeIssue.None), ("short", false, VaultStore.CodeIssue.Length),
            ("aaaaaaaaaaaa", false, VaultStore.CodeIssue.Weak), ("passwdpasswd", false, VaultStore.CodeIssue.Weak),
            ("123456789012", false, VaultStore.CodeIssue.Weak), ("четыре слова подряд", false, VaultStore.CodeIssue.None) })
        {
            using var value = Fake(code);
            Check(VaultStore.CheckCode(value, isPin) == expected, $"Code check: {code} is {expected}");
        }
        using var master = Fake("example passphrase for tests");
        using var pin = Fake("120483");
        using var weak = Fake("111111");
        using var phrase = Fake("another phrase for the file");
        var clock = new TestClock();
        var safe = new VaultStore(directory, clock);
        Wait(() => safe.UnlockAsync(master));
        var first = safe.Save("Первая", secret, 0);
        var second = safe.Save("Вторая", secret, 600);
        Check(!Wait(() => safe.ChangeCodeAsync(master, weak, true)) && safe.Failures == 0, "Reject a weak new code");
        Check(Wait(() => safe.ChangeCodeAsync(master, pin, true)) && safe.IsPin && Holds(safe, first, secret) && Holds(safe, second, secret),
            "Change a password to a PIN and keep every entry");
        safe.Dispose();
        safe = new VaultStore(directory, clock);
        Check(!Wait(() => safe.UnlockAsync(master)) && Wait(() => safe.UnlockAsync(pin)) && safe.List().Count == 2, "Only the new code opens the vault");
        for (int i = 0; i < 3; i++) Wait(() => safe.ChangeCodeAsync(master, phrase, false));
        Check(!safe.Unlocked && safe.WaitSeconds == 5, "Guessing the current code in an open session locks the vault");
        clock.Advance(5);
        Wait(() => safe.UnlockAsync(pin));

        string file = Path.Combine(directory, "transfer.cbvx");
        Check(Wait(() => safe.ExportAsync(file, phrase)) == 2 && !File.ReadAllText(file).Contains("Первая"), "Export entries under a separate password");
        foreach (var (target, code) in new[] { (safe.FileName, phrase), (safe.Copy, phrase), (file, pin) })
        {
            bool refused = false;
            try { Wait(() => safe.ExportAsync(target, code)); }
            catch (Exception ex) when (VaultStore.IsError(ex)) { refused = true; }
            Check(refused, "Refuse unsafe export: " + Path.GetFileName(target));
        }
        using var other = new VaultStore(Path.Combine(directory, "other"), clock);
        Wait(() => other.UnlockAsync(master));
        Check(Wait(() => other.ImportAsync(file, master)) == null && other.List().Count == 0, "Reject a wrong file password");
        Check(Wait(() => other.ImportAsync(file, phrase)) == 2 && Holds(other, first, secret) && other.List().Single(x => x.Id == second).Expires != 0,
            "Import into another vault keeps values and lifetimes");
        other.Save("Первая, изменена", secret, 0, first);
        Check(Wait(() => other.ImportAsync(file, phrase)) == 0 && other.List().Any(x => x.Name == "Первая, изменена"), "A repeated import changes nothing");
        bool rejected = false;
        try { Wait(() => other.ImportAsync(safe.FileName, phrase)); }
        catch (Exception ex) when (VaultStore.IsError(ex)) { rejected = true; }
        Check(rejected && other.List().Count == 2, "Reject a file that is not an export");
        safe.Dispose();
    }

    private static int TestVault()
    {
        output = Path.GetFullPath("artifacts");
        var app = new App();
        app.InitializeComponent();
        Ui.Apply(UiLanguage.Russian);
        string directory = Path.Combine(output, "runs", Guid.NewGuid().ToString("N"));
        var store = new LibraryStore(directory);
        var library = store.Load(out _);
        var clock = new TestClock();
        string file = Path.Combine(directory, "vault.cbv");
        using var master = Fake("example passphrase for tests");
        using var incorrect = Fake("example invalid input");
        using var pin = Fake("120483");
        using var shortPin = Fake("2345");
        static bool Unlock(VaultStore safe, SecureString input, bool usePin = false) =>
            Task.Run(() => safe.UnlockAsync(input, usePin)).GetAwaiter().GetResult();
        var secret = Encoding.Unicode.GetBytes("only-a-test-1234");
        var safe = new VaultStore(directory, clock);
        Check(VaultStore.Cooldown(2) == 0 && VaultStore.Cooldown(3) == 5 && VaultStore.Cooldown(8) == 160 &&
            VaultStore.Cooldown(9) == 300 && VaultStore.Cooldown(100) == 300, "Cooldown starts at the third failure and caps at five minutes");
        Check(!Unlock(safe, shortPin, true) && !File.Exists(file), "Decline short PIN without creating vault");
        Check(Unlock(safe, master) && safe.Unlocked && !safe.IsPin && safe.EraseAfter == 0, "Create password vault with deletion disabled");
        foreach (var limit in new[] { -1, 4, 101 })
        {
            bool rejected = false;
            try { safe.SetEraseLimit(limit); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected && safe.EraseAfter == 0, "Invalid deletion threshold rejected: " + limit);
        }
        Reject(() => store.Export(file, library), "Protect the vault file from normal library export");
        safe.SetSession(30);
        Guid permanent = safe.Save("Образец", secret, 0);
        Guid temporary = safe.Save("Временная запись", secret, 9);
        Check(safe.List().Count == 2, "Two records with independent lifetimes");
        bool same = false;
        safe.Use(permanent, value => same = value.SequenceEqual(secret));
        Check(same, "Exact round trip for synthetic value");
        Fit(new VaultWindow(safe, 900, true), "SafeList");
        var form = new VaultWindow(safe, 900, false);
        Click(form.NewButton);
        Fit(form, "SafeAdd");
        form.Value.Password = "typed-value";
        Click(form.RevealButton);
        Check(form.Plain.IsVisible == form.Value.IsVisible && form.Plain.Text == "typed-value" && form.Plain.Visibility == Visibility.Visible, "Show the typed password");
        Fit(form, "SafeReveal");
        form.Plain.Text = "edited-value";
        Click(form.RevealButton);
        Check(form.Value.Password == "edited-value" && form.Plain.Text.Length == 0 && form.Plain.Visibility == Visibility.Collapsed, "Hiding keeps the edit and clears the visible text");
        var settings = new VaultWindow(safe, 900, false);
        Click(settings.SecurityButton);
        Fit(settings, "SafePolicy");
        Click(settings.ChangeCodeButton);
        Fit(settings, "SafeCode");
        settings.ShowImport("sample.cbvx");
        Fit(settings, "SafeImport");
        Fit(new VaultWindow(safe, 900, true, target: "chrome — «Вход в личный кабинет»"), "SafeTarget");
        var content = File.ReadAllBytes(file);
        Check(content.AsSpan().IndexOf(secret) < 0 && content.AsSpan().IndexOf(Encoding.UTF8.GetBytes("Образец")) < 0, "Vault file contains no literal test values");
        store.Save(library with { SecretLifetimeSeconds = 43, VaultSessionSeconds = 91 });
        string export = Path.Combine(directory, "sample.json");
        store.Export(export, store.Load(out _));
        Check(new[]{ export, store.FileName, store.Backup }.All(path => !File.ReadAllText(path).Contains("only-a-test-1234")),
            "Ordinary library, backup and export are separate");
        Check(store.Load(out _).VaultSessionSeconds == 91 && store.Load(out _).SecretLifetimeSeconds == 43, "Persist default lifetime and session duration independently");
        clock.Advance(10);
        bool expiredRefused = false;
        try { safe.Use(temporary, _ => throw new Exception("Expired entry was exposed")); }
        catch (InvalidOperationException) { expiredRefused = true; }
        Check(expiredRefused, "Deadline enforced before next timer tick");
        safe.Tick();
        Check(safe.List().Single().Id == permanent, "Expired record removed, permanent record retained");
        safe.Save("Временная запись", secret, 5);
        clock.Advance(15);
        safe.Touch();
        clock.Advance(20);
        safe.Tick();
        Check(safe.Unlocked && safe.Remaining == 10, "Activity in the vault window extends the session");
        Holds(safe, permanent, secret);
        clock.Advance(10);
        safe.Touch();
        safe.Tick();
        Check(!safe.Unlocked, "Session ends despite recent vault use");
        safe.Dispose();
        safe = new VaultStore(directory, clock);
        bool blocked = false;
        try { safe.SetEraseLimit(5); }
        catch (InvalidOperationException) { blocked = true; }
        Check(blocked && safe.EraseAfter == 0, "Cannot enable erasure in a locked session");
        Check(!Unlock(safe, incorrect) && !Unlock(safe, incorrect) && !Unlock(safe, incorrect) &&
            safe.WaitSeconds == 5 && !safe.Unlocked, "Three rejected inputs start the cooldown");
        safe.Dispose();
        safe = new VaultStore(directory, clock);
        Check(safe.WaitSeconds == 5 && !Unlock(safe, master) && safe.Failures == 3, "Restart preserves cooldown and ignores submissions while locked");
        Fit(new VaultWindow(safe, 900, false), "SafeWait");
        clock.Advance(6);
        Check(Unlock(safe, master) && safe.Failures == 0 && safe.List().Single().Id == permanent, "Successful login resets count and retains permanent record");
        safe.SetEraseLimit(100);
        safe.SetEraseLimit(0);
        Check(safe.EraseAfter == 0 && safe.List().Count == 1, "Turning erasure back off retains the entries");
        safe.SetEraseLimit(5);
        safe.Lock();
        Check(!Unlock(safe, incorrect) && !Unlock(safe, incorrect) && !Unlock(safe, incorrect), "Optional erasure policy activated only in temporary test vault");
        clock.Advance(5);
        Check(!Unlock(safe, incorrect) && safe.WaitSeconds == 10 && !safe.Emptied, "Second cooldown doubles");
        clock.Advance(10);
        Check(!Unlock(safe, incorrect) && safe.Emptied, "Configured threshold clears only sandbox vault entries");
        clock.Advance(20);
        safe.Dispose();
        using var reopened = new VaultStore(directory, clock);
        Check(Unlock(reopened, master) && reopened.List().Count == 0 && store.Load(out _).Items.Count == library.Items.Count, "Erasure persisted, ordinary records untouched");
        using var pinVault = new VaultStore(Path.Combine(directory, "separate"), clock);
        Check(Unlock(pinVault, pin, true) && pinVault.IsPin, "Create separate PIN vault");
        pinVault.Save("Разовый", secret, 1);
        pinVault.Lock();
        clock.Advance(2);
        using var reboot = new VaultStore(Path.Combine(directory, "separate"), clock);
        Check(Unlock(reboot, pin) && reboot.List().Count == 0, "Startup removes expired entries before PIN unlock");
        Check(!new PasswordTarget(default, 0, []).InsertAsync(reboot, temporary).GetAwaiter().GetResult(), "No vault output without a verified password field");
        string empty = Path.Combine(directory, "empty");
        Directory.CreateDirectory(empty);
        File.WriteAllBytes(Path.Combine(empty, "vault.cbv"), []);
        using var unavailable = new VaultStore(empty, clock);
        Check(unavailable.Faulted && !Unlock(unavailable, master) && new FileInfo(unavailable.FileName).Length == 0, "Do not replace an unreadable vault during setup");
        TestVaultRecovery(Path.Combine(directory, "recovery"), secret);
        TestVaultCodes(Path.Combine(directory, "codes"), secret);
        CryptographicOperations.ZeroMemory(secret);
        Console.WriteLine($"Passed {total} vault checks");
        GC.KeepAlive(app);
        return 0;
    }
}
