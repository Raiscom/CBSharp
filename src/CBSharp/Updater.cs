using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace CBSharp;

// Package is null when the release has no file that can be installed automatically.
internal sealed record Release(Version Version, Uri Page, Uri? Package = null, string Name = "", long Size = 0, string Sha256 = "")
{
    // Plain text lines taken from the release description.
    internal string[] Notes { get; init; } = [];
}

// Reads the latest published release, downloads its package and replaces the program.
// Nothing about the user or the library is sent. Installation starts only on request.
internal sealed class Updater(HttpMessageHandler? handler = null)
{
    internal const string Repository = "Raiscom/CBSharp";
    internal const string ApplyArgument = "--apply-update", DoneArgument = "--updated", FailedArgument = "--update-failed";
    private const string Site = "https://github.com/" + Repository + "/", FolderPrefix = "CBSharp-update-", Program = "CBSharp.exe";
    private const long MaxPackage = 300L * 1024 * 1024;
    private static readonly string[] Files = [Program, "README.txt", "DOTNET-NOTICES.txt"];
    private readonly HttpClient http = Client(handler);

    private static HttpClient Client(HttpMessageHandler? handler)
    {
        var client = handler == null ? new HttpClient() : new HttpClient(handler);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CBSharp"); // Required by GitHub.
        return client;
    }

    internal static Version Current { get; } = Short(typeof(Updater).Assembly.GetName().Version!);
    private static Version Short(Version v) => new(v.Major, v.Minor, v.Build);

    // Only the published single-file program can replace itself. A build folder cannot.
    internal static bool CanInstall => !File.Exists(Path.Combine(AppContext.BaseDirectory, "CBSharp.dll"));

    internal static bool Installed
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\CBSharp");
                return key?.GetValue("InstallDir") is string folder && folder.Length > 0 &&
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).Equals(
                        Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (IsError(ex) || ex is ArgumentException or System.Security.SecurityException) { return false; }
        }
    }

    internal static bool IsError(Exception ex) => ex is HttpRequestException or OperationCanceledException or IOException
        or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException
        or Win32Exception or CryptographicException;

    // Null means that there is nothing newer, including a repository without releases.
    internal async Task<Release?> CheckAsync(bool installed, UiLanguage language)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var response = await http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", limit.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(limit.Token), Current, installed, language);
    }

    internal static Release? Parse(string json, Version current, bool installed, UiLanguage language)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tag_name", out var name) || name.GetString() is not string tag)
            throw new InvalidDataException();
        bool Flag(string key) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;
        if (Flag("draft") || Flag("prerelease")) return null;
        var match = Regex.Match(tag, @"^v?(\d{1,5}\.\d{1,5}\.\d{1,5})$");
        if (!match.Success) throw new InvalidDataException();
        var version = Version.Parse(match.Groups[1].Value);
        if (version <= current) return null;

        // Build the address here. Links in the response are checked, not trusted.
        var release = new Release(version, new Uri(Site + "releases/tag/" + tag))
        {
            Notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? Notes(body.GetString()!, language) : []
        };
        string file = $"CBSharp-{version}-" + (!installed ? "portable-win-x64.zip" : language == UiLanguage.English ? "setup-en-win-x64.msi" : "setup-win-x64.msi");
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return release;
        foreach (var asset in assets.EnumerateArray())
        {
            string? Text(string key) => asset.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (Text("name") != file) continue;
            if (Text("browser_download_url") == Site + $"releases/download/{tag}/{file}" &&
                Text("digest") is string digest && Regex.IsMatch(digest, "^sha256:[0-9a-fA-F]{64}$") &&
                asset.TryGetProperty("size", out var bytes) && bytes.TryGetInt64(out long size) && size is > 0 and <= MaxPackage)
                return release with { Package = new Uri(Text("browser_download_url")!), Name = file, Size = size, Sha256 = digest[7..] };
        }
        return release;
    }

    // Takes the bullet points under "What's new" and shows them as plain text, without links or pictures.
    internal static string[] Notes(string text, UiLanguage language)
    {
        string first = language == UiLanguage.English ? "What's new" : "Что нового", second = language == UiLanguage.English ? "Что нового" : "What's new";
        string[] lines = text.Length > 60_000 ? [] : text.Replace('’', '\'').ReplaceLineEndings("\n").Split('\n');
        string[] Section(string title) => lines.SkipWhile(x => !(x.StartsWith('#') && x.TrimStart('#', ' ').StartsWith(title, StringComparison.OrdinalIgnoreCase)))
            .Skip(1).TakeWhile(x => !x.StartsWith('#')).Where(x => x.StartsWith("- ") || x.StartsWith("* ")).Select(Plain).Where(x => x.Length > 0).Take(12).ToArray();
        var found = Section(first);
        return found.Length > 0 ? found : Section(second);
    }

    private static string Plain(string line)
    {
        line = Regex.Replace(line[2..], @"!\[[^\]]*\]\([^)]*\)", "");
        line = Regex.Replace(line, @"\[([^\]]*)\]\([^)]*\)", "$1");
        line = new string(line.Replace("**", "").Replace("`", "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return line.Length > 400 ? line[..(char.IsHighSurrogate(line[398]) ? 398 : 399)] + "…" : line;
    }

    internal async Task<string> DownloadAsync(Release release, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        if (release.Package == null) throw new InvalidOperationException();
        string folder = Path.Combine(Path.GetTempPath(), FolderPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string file = Path.Combine(folder, release.Name);
            using var response = await http.GetAsync(release.Package, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
            await using (var target = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[128 * 1024];
                int percent = -1;
                while (true)
                {
                    // A stalled connection must not leave the update hanging.
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    idle.CancelAfter(TimeSpan.FromSeconds(60));
                    int read = await source.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    total += read;
                    if (total > release.Size) throw new InvalidDataException();
                    hash.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                    if (percent != (percent = (int)(total * 100 / release.Size))) progress?.Report(percent);
                }
            }
            if (total != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            return file;
        }
        catch
        {
            Remove(folder);
            throw;
        }
    }

    // A running program cannot be replaced. A copy in the download folder waits for it to exit.
    internal static void Launch(string package)
    {
        string source = Environment.ProcessPath!, helper = Path.Combine(Path.GetDirectoryName(package)!, Program);
        File.Copy(source, helper, true);
        using var process = Process.Start(new ProcessStartInfo(helper, [ApplyArgument, Environment.ProcessId.ToString(), package, source])
        {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(package)!
        }) ?? throw new InvalidOperationException();
    }

    internal static int Apply(string[] args)
    {
        if (args.Length != 4 || !int.TryParse(args[1], out int id)) return 2;
        string package = Path.GetFullPath(args[2]), target = Path.GetFullPath(args[3]);
        try
        {
            using var running = Process.GetProcessById(id);
            if (!running.WaitForExit(60_000)) return 3;
        }
        catch (ArgumentException) { } // Already closed.
        bool done;
        try { done = Path.GetExtension(package).Equals(".msi", StringComparison.OrdinalIgnoreCase) ? Install(package) : Replace(package, Path.GetDirectoryName(target)!); }
        catch (Exception ex) when (IsError(ex)) { done = false; }
        try
        {
            using var next = Process.Start(new ProcessStartInfo(target, [done ? DoneArgument : FailedArgument, Path.GetDirectoryName(package)!])
            {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)!
            });
        }
        catch (Exception ex) when (IsError(ex)) { return 1; }
        return done ? 0 : 1;
    }

    private static bool Install(string package)
    {
        using var setup = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
            ["/i", package, "/passive", "/norestart"]) { UseShellExecute = false });
        if (setup == null) return false;
        setup.WaitForExit();
        return setup.ExitCode is 0 or 3010;
    }

    // Replaces the program files by name. Data is never touched, and any failure restores the old files.
    internal static bool Replace(string package, string folder)
    {
        var staged = new List<string>();
        var kept = new List<string>();
        var placed = new List<string>();
        try
        {
            using (var archive = ZipFile.OpenRead(package))
                foreach (string name in Files)
                {
                    var entry = archive.GetEntry(name);
                    if (entry == null || entry.Length is <= 0 or > MaxPackage) throw new InvalidDataException();
                    string file = Path.Combine(folder, name);
                    staged.Add(file);
                    entry.ExtractToFile(file + ".new", true);
                }
            foreach (string file in staged)
            {
                if (File.Exists(file)) { Move(file, file + ".old"); kept.Add(file); }
                Move(file + ".new", file);
                placed.Add(file);
            }
        }
        catch (Exception ex) when (IsError(ex))
        {
            foreach (string file in placed.Where(x => !kept.Contains(x))) TryDelete(file);
            foreach (string file in kept) Move(file + ".old", file);
            foreach (string file in staged) TryDelete(file + ".new");
            return false;
        }
        foreach (string file in kept) TryDelete(file + ".old");
        return true;
    }

    // The program or an antivirus may hold a file for a moment after exit.
    private static void Move(string from, string to)
    {
        for (int i = 0; ; i++)
        {
            try { File.Move(from, to, true); return; }
            catch (Exception ex) when (i < 20 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(250); }
        }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (IsError(ex)) { }
    }

    // Deletes only folders created by this class: the given one, and any left by an interrupted download.
    internal static void Cleanup(string? folder)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        try
        {
            foreach (var old in new DirectoryInfo(root).GetDirectories(FolderPrefix + "*"))
                if (old.CreationTimeUtc < DateTime.UtcNow.AddDays(-1)) Remove(old.FullName);
            if (folder == null) return;
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (Path.GetFileName(folder).StartsWith(FolderPrefix, StringComparison.Ordinal) &&
                root.Equals(Path.GetDirectoryName(folder), StringComparison.OrdinalIgnoreCase)) Remove(folder);
        }
        catch (Exception ex) when (IsError(ex) || ex is ArgumentException) { }
    }

    private static void Remove(string folder)
    {
        for (int i = 0; i < 10 && Directory.Exists(folder); i++)
        {
            try { Directory.Delete(folder, true); }
            catch (Exception ex) when (IsError(ex)) { Thread.Sleep(300); }
        }
    }
}
