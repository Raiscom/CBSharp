using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CBSharp.Tests;

// Answers are built in memory. These checks never contact GitHub.
internal static partial class Program
{
    private sealed class Answers(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(reply(request));
    }

    private static string ReleaseJson(string tag, string file, long size, string digest, string? url = null, string flags = "") =>
        $$"""{"tag_name":"{{tag}}","body":{{System.Text.Json.JsonSerializer.Serialize(Description)}},{{flags}}"assets":[{"name":"other.txt","size":1},{"name":"{{file}}","size":{{size}},"digest":"{{digest}}","browser_download_url":"{{url ?? $"https://github.com/{Updater.Repository}/releases/download/{tag}/{file}"}}"}]}""";

    private const string Description = "Intro\r\n\r\n### Что нового\r\n\r\n- **Круг.** Стал [удобнее](https://example.com/a) и `быстрее`.\r\n- Второй пункт\r\nобычная строка\r\n- ![картинка](https://example.com/b.png)\r\n\r\n### What's new\r\n\r\n- **Wheel.** Easier.\r\n\r\n### Как обновиться\r\n\r\n- не показывать\r\n";

    private static void TestUpdates()
    {
        Check(Updater.Notes(Description, UiLanguage.Russian).SequenceEqual(["Круг. Стал удобнее и быстрее.", "Второй пункт"]) &&
            Updater.Notes(Description, UiLanguage.English).SequenceEqual(["Wheel. Easier."]), "Read what is new from the release as plain text");
        Check(Updater.Notes("### Что нового\n- пункт", UiLanguage.English).SequenceEqual(["пункт"]) && Updater.Notes("просто текст", UiLanguage.Russian).Length == 0 &&
            Updater.Notes("### Что нового\n" + string.Concat(Enumerable.Repeat("- " + new string('я', 900) + "\n", 50)), UiLanguage.Russian) is { Length: 12 } many && many.All(x => x.Length <= 400), "A missing or huge description is handled");
        Check(Changes.All[0].Version == Updater.Current.ToString() && Changes.All.All(x => x.Ru.Length == x.En.Length && x.Ru.Length > 0), "This version has a list of changes in both languages");
        var old = new Version(0, 7, 0);
        string digest = "sha256:" + new string('a', 64);
        const string zip = "CBSharp-0.8.0-portable-win-x64.zip";
        Release? Read(string json, bool installed = false, UiLanguage language = UiLanguage.Russian) => Updater.Parse(json, old, installed, language);
        var found = Read(ReleaseJson("v0.8.0", zip, 10, digest))!;
        Check(found.Version == new Version(0, 8, 0) && found.Package != null && found.Name == zip && found.Size == 10, "Find a newer portable release");
        Check(Read(ReleaseJson("0.8.0", "CBSharp-0.8.0-setup-win-x64.msi", 10, digest), true)!.Package != null &&
            Read(ReleaseJson("0.8.0", "CBSharp-0.8.0-setup-en-win-x64.msi", 10, digest), true, UiLanguage.English)!.Package != null, "Choose the installer by language");
        Check(new[] { "v0.7.0", "v0.6.9", "0.0.1" }.All(tag => Read(ReleaseJson(tag, zip, 10, digest)) == null) &&
            Read(ReleaseJson("v0.10.0", zip, 10, digest)) != null, "Compare versions as numbers and never downgrade");
        Check(Read(ReleaseJson("v0.8.0", zip, 10, digest, flags: "\"draft\":true,")) == null &&
            Read(ReleaseJson("v0.8.0", zip, 10, digest, flags: "\"prerelease\":true,")) == null, "Skip drafts and previews");
        Check(new[]
            {
                ReleaseJson("v0.8.0", zip, 10, ""), ReleaseJson("v0.8.0", zip, 10, "md5:123"), ReleaseJson("v0.8.0", zip, 0, digest),
                ReleaseJson("v0.8.0", zip, long.MaxValue, digest), ReleaseJson("v0.8.0", zip, 10, digest, "https://example.com/" + zip),
                ReleaseJson("v0.8.0", zip, 10, digest, "http://github.com/" + Updater.Repository + "/releases/download/v0.8.0/" + zip), "{\"tag_name\":\"v0.8.0\"}"
            }.All(json => Read(json) is { Package: null } page && page.Page.AbsoluteUri == $"https://github.com/{Updater.Repository}/releases/tag/v0.8.0"),
            "Without a trusted file only the release page is offered");
        foreach (var json in new[] { "[]", "{}", "{", "{\"tag_name\":\"latest\"}", "{\"tag_name\":\"v1.0.0/../x\"}" })
            Reject(() => Read(json), "Reject an unexpected answer: " + json);

        // Continuations run on the pool, so waiting here cannot block them.
        static T Sync<T>(Func<Task<T>> run) => Task.Run(run).GetAwaiter().GetResult();
        var none = new Updater(new Answers(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Check(Sync(() => none.CheckAsync(false, UiLanguage.Russian)) == null, "A repository without releases has no updates");
        Uri? asked = null;
        string agent = "";
        var live = new Updater(new Answers(request =>
        {
            asked = request.RequestUri;
            agent = request.Headers.UserAgent.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ReleaseJson("v99.0.0", "CBSharp-99.0.0-portable-win-x64.zip", 10, digest)) };
        }));
        Check(Sync(() => live.CheckAsync(false, UiLanguage.Russian))?.Version.Major == 99 && agent == "CBSharp" &&
            asked!.AbsoluteUri == $"https://api.github.com/repos/{Updater.Repository}/releases/latest", "The request contains nothing about the user");

        var package = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("synthetic package ", 40000)));
        var good = found with { Size = package.Length, Sha256 = Convert.ToHexString(SHA256.HashData(package)) };
        var server = new Updater(new Answers(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) }));
        string file = Sync(() => server.DownloadAsync(good));
        Check(File.ReadAllBytes(file).SequenceEqual(package) && Path.GetFileName(file) == zip, "Download a package with a matching checksum");
        string work = Path.GetDirectoryName(file)!;
        Updater.Cleanup(work);
        Check(!Directory.Exists(work), "Remove the download folder afterwards");
        int Folders() => Directory.GetDirectories(Path.GetTempPath(), "CBSharp-update-*").Length;
        int before = Folders();
        foreach (var (bad, name) in new[] { (good with { Sha256 = new string('0', 64) }, "checksum"), (good with { Size = package.Length - 1 }, "longer file"), (good with { Size = package.Length + 1 }, "shorter file") })
            Reject(() => Sync(() => server.DownloadAsync(bad)), "Reject a download with a wrong " + name);
        Check(Folders() == before, "Rejected downloads leave no files");

        string folder = Path.Combine(output, "runs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "Data"));
        string[] names = ["CBSharp.exe", "README.txt", "DOTNET-NOTICES.txt"];
        foreach (var name in names) File.WriteAllText(Path.Combine(folder, name), "old " + name);
        File.WriteAllText(Path.Combine(folder, "Data", "library.json"), "mine");
        string Pack(string label, params string[] entries)
        {
            string target = Path.Combine(output, "runs", Guid.NewGuid().ToString("N") + ".zip");
            using var archive = ZipFile.Open(target, ZipArchiveMode.Create);
            foreach (var entry in entries)
                using (var writer = new StreamWriter(archive.CreateEntry(entry).Open())) writer.Write(label + entry);
            return target;
        }
        bool Holds(string label) => names.All(name => File.ReadAllText(Path.Combine(folder, name)) == label + name) &&
            File.ReadAllText(Path.Combine(folder, "Data", "library.json")) == "mine" && Directory.GetFiles(folder).Length == 3;
        Check(!Updater.Replace(Pack("new ", names[0], names[1]), folder) && Holds("old "), "An incomplete package changes nothing");
        using (File.Open(Path.Combine(folder, names[2]), FileMode.Open, FileAccess.Read, FileShare.Read))
            Check(!Updater.Replace(Pack("new ", names), folder) && Holds("old "), "A locked file restores the previous version");
        Check(Updater.Replace(Pack("new ", [.. names, "Data/library.json", "../outside.txt"]), folder) && Holds("new ") &&
            !File.Exists(Path.Combine(folder, "..", "outside.txt")), "Replace the program files and keep the user's data");
        Updater.Cleanup(folder);
        Check(Directory.Exists(folder), "Cleanup ignores folders it did not create");
    }

    private static void TestUpdateMenu(MainWindow window, TrayPanel tray)
    {
        double height = tray.Height;
        var state = new UpdateState(new Updater(new Answers(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(ReleaseJson("v99.1.0", "CBSharp-99.1.0-portable-win-x64.zip", 10, "sha256:" + new string('a', 64)))
        })));
        Check(!state.Offered && tray.UpdateItem.Visibility == Visibility.Collapsed, "No update item without a newer version");
        Task.Run(() => state.CheckAsync(false, UiLanguage.English, quiet: true)).GetAwaiter().GetResult();
        window.Updates = state;
        window.RefreshUpdates();
        tray.Refresh();
        Check(state.Status == UpdateState.Step.Available && window.UpdateButton.Content.ToString() == "Update to 99.1.0" &&
            tray.UpdateItem.Visibility == Visibility.Visible && tray.Height > height, "Settings and tray offer the new version");
        Render(tray, "TrayUpdate");
        void Inside(UpdateWindow shown, string name) => RenderView((FrameworkElement)shown.Content, name, new Size(430, 372));
        int accepted = 0;
        Version? postponed = null;
        var offer = new UpdateWindow(state, true);
        offer.Accepted += () => accepted++;
        offer.Postponed += version => postponed = version;
        Inside(offer, "Update");
        Check(offer.OldVersion.Text == Updater.Current.ToString() && offer.NewVersion.Text == "99.1.0" && offer.PageText.Text == "github.com/Raiscom/CBSharp/releases/tag/v99.1.0" &&
            offer.ActionButton.Content.ToString() == "Download" && offer.News.Visibility == Visibility.Visible && offer.NewsLines.Children.Count == 1, "The update window shows both versions and the release address");
        Click(offer.ActionButton);
        Check(accepted == 1 && state.Status == UpdateState.Step.Available, "Nothing is downloaded before the user agrees");
        Click(offer.LaterButton);
        Check(postponed == new Version(99, 1, 0), "Later postpones this version");
        window.PostponeUpdate(postponed!);
        Check(window.Data.PostponedUpdate == "99.1.0" && state.Offered, "A postponed version stays in the menu");
        bool downloaded = Task.Run(() => state.DownloadAsync()).GetAwaiter().GetResult();
        Check(!downloaded && state.Status == UpdateState.Step.Failed && state.Package == null, "A damaged download is not offered for installation");
        offer = new UpdateWindow(state, true);
        Check(offer.ActionButton.Content.ToString() == "Try again", "A failed download can be repeated");
        offer.Close();
        window.Updates = null;
        window.RefreshUpdates();
        tray.Refresh();
        Check(tray.Height == height, "Tray menu returns to its usual size");

        var package = new byte[3000];
        var whole = new UpdateState(new Updater(new Answers(request => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = request.RequestUri!.Host == "api.github.com" ? new StringContent(ReleaseJson("v99.1.0", "CBSharp-99.1.0-portable-win-x64.zip", package.Length, "sha256:" + Convert.ToHexString(SHA256.HashData(package))))
                : new ByteArrayContent(package)
        })));
        Task.Run(() => whole.CheckAsync(false, UiLanguage.English, quiet: true)).GetAwaiter().GetResult();
        Check(Task.Run(() => whole.DownloadAsync()).GetAwaiter().GetResult(), "Download the offered version");
        offer = new UpdateWindow(whole, true);
        Inside(offer, "UpdateReady");
        Check(offer.ActionButton.Content.ToString() == "Install" && offer.Track.Visibility == Visibility.Collapsed, "Installing is a separate decision after the download");
        offer.Close();
        Updater.Cleanup(Path.GetDirectoryName(whole.Package));
    }

    private static void TestHelp(MainWindow window, string suffix)
    {
        bool requested = false;
        window.HelpRequested = () => requested = true;
        Click(window.HelpButton);
        Check(requested, "The editor opens the guide" + suffix);
        var help = new HelpWindow(window);
        for (int i = 0; i < help.Count; i++)
        {
            help.Show(i);
            Render(help, "Help" + (i + 1) + suffix);
            Check(i == help.WhatsNew ? help.Picture.Child == null && help.News.Children.Count > 3 && help.News.Visibility == Visibility.Visible :
                help.Picture.Child != null && help.Steps.Children.Count == 4 && help.News.Visibility == Visibility.Collapsed && help.Scroller.ScrollableHeight == 0, $"Guide page {i + 1} is complete{suffix}");
        }
        Click(help.PreviousButton);
        Check(help.Topics.SelectedIndex == help.Count - 2, "Go back one page" + suffix);
        help.Close();
    }
}
