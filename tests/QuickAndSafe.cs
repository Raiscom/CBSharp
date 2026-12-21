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
        var settings = new VaultWindow(safe, 900, false);
        Click(settings.SecurityButton);
        Fit(settings, "SafePolicy");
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
        clock.Advance(20);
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
        CryptographicOperations.ZeroMemory(secret);
        Console.WriteLine($"Passed {total} vault checks");
        GC.KeepAlive(app);
        return 0;
    }
}
