using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CBSharp;

// The library, its backup and export never see a vault record. DPAPI protects
// the whole document for this Windows user. Each name and value is separately
// authenticated under the master key so expiry works even with the vault locked.
internal sealed class VaultStore : IDisposable
{
    internal sealed record Row(Guid Id, string Name, long Expires);
    private sealed record Entry(Guid Id, long Expires, byte[] Name, byte[] Secret);
    private sealed record Document(int Version, bool Pin, byte[] Salt, byte[] Check, Entry[] Entries,
        int Failures = 0, long RetryAt = 0, int EraseAfter = 0, bool Emptied = false);

    private const int Iterations = 600_000, NonceSize = 12, TagSize = 16, Limit = 1024, MaxBytes = 8_388_608;
    internal const int SecretLimit = 512, MinimumMaster = 12;
    internal const long MaxSeconds = 31_536_000_000L;
    private static readonly byte[] Purpose = "CBSharp.Vault.v1"u8.ToArray();
    private static readonly byte[] Transfer = "CBSharp.Vault.Export.v1"u8.ToArray();
    private readonly TimeProvider time;
    private readonly string path;
    private Document? data;
    private byte[]? key;
    private long sessionStart;
    private DateTimeOffset unlockedAt;
    internal int Failures => data?.Failures ?? 0;
    internal int EraseAfter => data?.EraseAfter ?? 0;
    internal bool Emptied => data?.Emptied == true;
    // Count the pause on the monotonic clock. Changing the Windows time neither skips nor extends it.
    private long pauseStart;
    private double pause;
    internal int WaitSeconds => pause <= 0 ? 0 : (int)Math.Max(0, Math.Ceiling(pause - time.GetElapsedTime(pauseStart).TotalSeconds));
    private void Pause(double seconds)
    {
        pause = seconds;
        pauseStart = time.GetTimestamp();
    }
    internal bool IsPin => data?.Pin == true;
    internal long SessionSeconds { get; private set; } = 120;
    internal long Remaining => !Unlocked ? 0 : Math.Max(0, SessionSeconds - (long)Math.Max(
        time.GetElapsedTime(sessionStart).TotalSeconds, (time.GetUtcNow() - unlockedAt).TotalSeconds));
    internal void SetSession(long seconds)
    {
        if (seconds is < 1 or > MaxSeconds) throw new ArgumentOutOfRangeException(nameof(seconds));
        SessionSeconds = seconds;
        if (Remaining == 0 && Unlocked) Lock();
    }
    // Called for typing and clicks in the vault window. Reading an entry does not extend the session.
    internal void Touch()
    {
        if (!Unlocked || Remaining == 0) return;
        sessionStart = time.GetTimestamp();
        unlockedAt = time.GetUtcNow();
    }
    private int generation;
    internal bool Exists => data != null;
    internal bool Unlocked => key != null;
    internal string FileName => path;
    internal string Copy => path + ".bak";
    internal bool Faulted { get; private set; }
    internal bool Restored { get; private set; }
    // Changes already applied in memory that still have to reach the disk.
    private bool unsaved, staleCopy;
    internal event Action? Changed;

    internal VaultStore(string folder, TimeProvider? clock = null)
    {
        time = clock ?? TimeProvider.System;
        path = Path.Combine(folder, "vault.cbv");
        Load();
    }

    // Reopen after a fault. The file may have been in use when it was first read.
    internal void Retry()
    {
        if (!Faulted) return;
        Lock();
        Load();
    }

    private void Load()
    {
        Faulted = Restored = false;
        data = null;
        try
        {
            if (File.Exists(path) || File.Exists(Copy))
            {
                try { data = Parse(path); }
                catch (Exception ex) when (File.Exists(Copy) &&
                    ex is FileNotFoundException or CryptographicException or JsonException or InvalidDataException)
                {
                    // Read the copy before touching the damaged original.
                    var copy = Parse(Copy);
                    if (File.Exists(path)) File.Move(path, path + "." + Guid.NewGuid().ToString("N") + ".damaged");
                    File.Copy(Copy, path);
                    data = copy;
                    Restored = true;
                }
                Pause(Math.Clamp((data.RetryAt - time.GetUtcNow().UtcTicks) / (double)TimeSpan.TicksPerSecond, 0, Cooldown(data.Failures)));
                staleCopy = true;
                Tick();
            }
        }
        catch (Exception ex) when (IsError(ex)) { Faulted = true; }
    }

    private static Document Parse(string file)
    {
        if (new FileInfo(file).Length is <= 0 or > MaxBytes) throw new InvalidDataException();
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(file), Purpose, DataProtectionScope.CurrentUser);
        try { return Validate(JsonSerializer.Deserialize<Document>(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static Document Validate(Document? source)
    {
        if (source is not { Version: 1, Salt.Length: 32, Check.Length: 28, Entries.Length: <= Limit }
            || source.Failures is < 0 or > 10000 || source.RetryAt < 0 || !ValidLimit(source.EraseAfter)
            || source.Entries.Any(e => e == null || e.Id == Guid.Empty || e.Expires < 0 ||
            e.Expires > DateTime.MaxValue.Ticks || e.Name is not { Length: > 28 and <= 400 } ||
            e.Secret is not { Length: > 28 and <= 1052 } || e.Secret.Length % 2 != 0)
            || source.Entries.Select(e => e.Id).Distinct().Count() != source.Entries.Length)
            throw new InvalidDataException();
        return source;
    }

    internal static bool IsError(Exception ex) => LibraryStore.IsFileError(ex) ||
        ex is CryptographicException or InvalidOperationException or ArgumentException or NotSupportedException;

    internal static byte[] Read(SecureString source)
    {
        var buffer = GC.AllocateArray<byte>(source.Length * 2, pinned: true);
        IntPtr ptr = Marshal.SecureStringToGlobalAllocUnicode(source);
        try { Marshal.Copy(ptr, buffer, 0, buffer.Length); }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(ptr); }
        return buffer;
    }

    internal static bool Match(SecureString a, SecureString b)
    {
        var first = Read(a);
        try
        {
            var second = Read(b);
            try { return CryptographicOperations.FixedTimeEquals(first, second); }
            finally { CryptographicOperations.ZeroMemory(second); }
        }
        finally { CryptographicOperations.ZeroMemory(first); }
    }

    // Only the KDF runs in the background. Every document mutation is serialized
    // on the dispatcher. Closing the window or locking Windows invalidates a pending unlock.
    internal async Task<bool> UnlockAsync(SecureString password, bool createPin = false)
    {
        bool pin = data?.Pin ?? createPin;
        if (Faulted || Unlocked || WaitSeconds > 0 || password.Length is 0 or > 256 ||
            (!Exists && CheckCode(password, pin) != CodeIssue.None)) return false;
        int attempt = ++generation;
        byte[] salt = data?.Salt ?? RandomNumberGenerator.GetBytes(32);
        var derived = await DeriveAsync(password, salt);
        try
        {
            if (attempt != generation || Faulted) return false;
            if (data == null)
                Write(new Document(1, pin, salt, Seal(derived, [], Purpose), []));
            else
            {
                try { Open(derived, data.Check, Purpose, Span<byte>.Empty); }
                catch (AuthenticationTagMismatchException)
                {
                    RegisterFailure();
                    return false;
                }
                if (Failures != 0 || Emptied)
                    Apply(data with { Failures = 0, RetryAt = 0, Emptied = false });
            }
            Pause(0);
            Restored = false;
            key = derived;
            sessionStart = time.GetTimestamp();
            unlockedAt = time.GetUtcNow();
            return true;
        }
        finally
        {
            if (!ReferenceEquals(key, derived)) CryptographicOperations.ZeroMemory(derived);
        }
    }

    private static async Task<byte[]> DeriveAsync(SecureString password, byte[] salt)
    {
        var input = Read(password);
        var derived = GC.AllocateArray<byte>(32, pinned: true);
        try
        {
            await Task.Run(() => Rfc2898DeriveBytes.Pbkdf2(input, salt, derived, Iterations, HashAlgorithmName.SHA256));
            return derived;
        }
        finally { CryptographicOperations.ZeroMemory(input); }
    }

    internal enum CodeIssue { None, Length, Digits, Weak }

    // Applies to new codes only, so an existing vault always opens with its old one.
    internal static CodeIssue CheckCode(SecureString code, bool pin)
    {
        if (pin ? code.Length is < 6 or > 12 : code.Length is < MinimumMaster or > 256) return CodeIssue.Length;
        var bytes = Read(code);
        try
        {
            var text = MemoryMarshal.Cast<byte, char>(bytes);
            if (pin && text.IndexOfAnyExceptInRange('0', '9') >= 0) return CodeIssue.Digits;
            int distinct = 0;
            for (int i = 0; i < text.Length; i++) if (text[..i].IndexOf(text[i]) < 0) distinct++;
            if (distinct < (pin ? 3 : 5)) return CodeIssue.Weak;
            // 123123, abcabcabcabc
            for (int size = 1; size <= text.Length / 2; size++)
                if (text.Length % size == 0 && text[size..].SequenceEqual(text[..^size])) return CodeIssue.Weak;
            // 123456, 987654, 789012
            if (text.IndexOfAnyExceptInRange('0', '9') >= 0) return CodeIssue.None;
            int step = (text[1] - text[0] + 10) % 10;
            if (step is not (1 or 9)) return CodeIssue.None;
            for (int i = 2; i < text.Length; i++)
                if ((text[i] - text[i - 1] + 10) % 10 != step) return CodeIssue.None;
            return CodeIssue.Weak;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    // A wrong current code counts as a failed login. Otherwise an open session would allow guessing it.
    internal async Task<bool> ChangeCodeAsync(SecureString current, SecureString next, bool pin)
    {
        RequireKey();
        if (current.Length is 0 or > 256 || CheckCode(next, pin) != CodeIssue.None) return false;
        int attempt = ++generation;
        byte[] salt = RandomNumberGenerator.GetBytes(32);
        var old = await DeriveAsync(current, data!.Salt);
        try
        {
            if (attempt != generation) return false;
            if (!CryptographicOperations.FixedTimeEquals(old, RequireKey()))
            {
                RegisterFailure();
                if (WaitSeconds > 0 || Emptied) Lock();
                return false;
            }
        }
        finally { CryptographicOperations.ZeroMemory(old); }
        var fresh = await DeriveAsync(next, salt);
        try
        {
            if (attempt != generation) return false;
            var previous = RequireKey();
            Write(data! with { Pin = pin, Salt = salt, Check = Seal(fresh, [], Purpose), Failures = 0, RetryAt = 0,
                Entries = Reseal(data!.Entries, previous, fresh) });
            key = fresh;
            CryptographicOperations.ZeroMemory(previous);
            Pause(0);
            return true;
        }
        finally { if (!ReferenceEquals(key, fresh)) CryptographicOperations.ZeroMemory(fresh); }
    }

    private Entry[] Reseal(IEnumerable<Entry> entries, byte[] from, byte[] to)
    {
        byte[] Convert(Entry e, byte[] field, byte kind)
        {
            var plain = GC.AllocateArray<byte>(field.Length - NonceSize - TagSize, pinned: true);
            try
            {
                var context = Binding(e.Id, e.Expires, kind);
                Open(from, field, context, plain);
                return Seal(to, plain, context);
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        return entries.Where(e => !Expired(e)).Select(e => e with { Name = Convert(e, e.Name, 1), Secret = Convert(e, e.Secret, 2) }).ToArray();
    }

    // The exported file has no DPAPI layer, so it opens in another Windows profile.
    // Its own passphrase is the only protection. A short PIN is never accepted here.
    internal async Task<int> ExportAsync(string file, SecureString phrase)
    {
        RequireKey();
        if (CheckCode(phrase, false) != CodeIssue.None) throw new ArgumentException();
        string full = Path.GetFullPath(file), folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (new[] { "vault.cbv", "vault.cbv.bak", "library.json", "library.json.bak" }.Any(name =>
            string.Equals(full, Path.Combine(folder, name), StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException();
        byte[] salt = RandomNumberGenerator.GetBytes(32);
        var outer = await DeriveAsync(phrase, salt);
        try
        {
            var entries = Reseal(data!.Entries, RequireKey(), outer);
            Replace(full, JsonSerializer.SerializeToUtf8Bytes(new Document(1, false, salt, Seal(outer, [], Transfer), entries)), true, 1);
            return entries.Length;
        }
        finally { CryptographicOperations.ZeroMemory(outer); }
    }

    // Returns null for a wrong passphrase. Entries that are already in the vault are kept as they are.
    internal async Task<int?> ImportAsync(string file, SecureString phrase)
    {
        RequireKey();
        if (phrase.Length is 0 or > 256) return null;
        if (new FileInfo(file).Length is <= 0 or > MaxBytes) throw new InvalidDataException();
        var source = Validate(JsonSerializer.Deserialize<Document>(File.ReadAllBytes(file)));
        var outer = await DeriveAsync(phrase, source.Salt);
        try
        {
            var current = RequireKey();
            try { Open(outer, source.Check, Transfer, Span<byte>.Empty); }
            catch (AuthenticationTagMismatchException) { return null; }
            var known = data!.Entries.Select(e => e.Id).ToHashSet();
            var added = Reseal(source.Entries.Where(e => !known.Contains(e.Id)), outer, current);
            if (added.Length == 0) return 0;
            if (data!.Entries.Length + added.Length > Limit) throw new InvalidOperationException();
            Write(data! with { Entries = [..data!.Entries, ..added] });
            return added.Length;
        }
        finally { CryptographicOperations.ZeroMemory(outer); }
    }

    internal static int Cooldown(int failures) => failures < 3 ? 0 : Math.Min(300, 5 << Math.Min(6, failures - 3));

    private void RegisterFailure()
    {
        int count = Math.Min(10000, Failures + 1);
        int seconds = Cooldown(count);
        long retry = seconds == 0 ? 0 : time.GetUtcNow().AddSeconds(seconds).UtcTicks;
        bool wipe = EraseAfter > 0 && count >= EraseAfter && !Emptied;
        Pause(seconds);
        Apply(data! with { Failures = count, RetryAt = retry, Emptied = wipe || Emptied,
            Entries = wipe ? [] : data!.Entries });
    }

    private static bool ValidLimit(int limit) => limit == 0 || limit is >= 5 and <= 100;

    internal void SetEraseLimit(int limit)
    {
        RequireKey();
        if (!ValidLimit(limit)) throw new ArgumentOutOfRangeException(nameof(limit));
        Write(data! with { EraseAfter = limit });
    }

    private static byte[] Seal(byte[] key, ReadOnlySpan<byte> plain, ReadOnlySpan<byte> context)
    {
        byte[] output = new byte[NonceSize + TagSize + plain.Length];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, output.AsSpan(NonceSize + TagSize), output.AsSpan(NonceSize, TagSize), context);
        return output;
    }

    private static void Open(byte[] key, byte[] bytes, ReadOnlySpan<byte> context, Span<byte> output)
    {
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(bytes.AsSpan(0, NonceSize), bytes.AsSpan(NonceSize + TagSize), bytes.AsSpan(NonceSize, TagSize), output, context);
    }

    private static byte[] Binding(Guid id, long expires, byte field)
    {
        byte[] context = new byte[25];
        id.TryWriteBytes(context);
        BinaryPrimitives.WriteInt64LittleEndian(context.AsSpan(16), expires);
        context[24] = field;
        return context;
    }

    // For changes that must hold even if the file is in use: expiry, failed logins and erasure.
    // They take effect in memory at once. Tick keeps trying to store them.
    private void Apply(Document next)
    {
        try { Write(next, 1); }
        catch (Exception ex) when (IsError(ex)) { data = next; unsaved = true; }
    }

    private void Write(Document next, int attempts = 4)
    {
        if (Faulted) throw new InvalidOperationException();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(next);
        byte[] protectedData;
        try { protectedData = ProtectedData.Protect(content, Purpose, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(content); }
        Replace(path, protectedData, data != null, attempts);
        data = next;
        unsaved = false;
        staleCopy = true;
        Mirror();
    }

    // The copy always holds the current state. A previous version could keep deleted passwords.
    private void Mirror()
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (!File.Exists(Copy) || !File.ReadAllBytes(Copy).AsSpan().SequenceEqual(bytes)) Replace(Copy, bytes, true, 1);
            staleCopy = false;
        }
        catch (Exception ex) when (IsError(ex)) { }
    }

    // Antivirus and backup tools can hold the file for a moment.
    private static void Replace(string file, byte[] bytes, bool overwrite, int attempts)
    {
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            for (int i = 1; ; i++)
            {
                try { File.Move(temporary, file, overwrite); return; }
                catch (Exception ex) when (i < attempts && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(40); }
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal void Lock()
    {
        generation++;
        if (key == null) return;
        CryptographicOperations.ZeroMemory(key);
        key = null;
        Changed?.Invoke();
    }

    internal void Tick()
    {
        if (Unlocked && Remaining == 0) Lock();
        if (Faulted || data == null) return;
        if (data.Entries.Any(Expired))
        {
            Apply(data with { Entries = data.Entries.Where(e => !Expired(e)).ToArray() });
            Changed?.Invoke();
        }
        else if (unsaved) Apply(data);
        else if (staleCopy) Mirror();
    }

    private bool Expired(Entry e) => e.Expires != 0 && e.Expires <= time.GetUtcNow().UtcTicks;
    internal bool Contains(Guid id) => Unlocked && Remaining > 0 && data!.Entries.Any(x => x.Id == id && !Expired(x));
    private byte[] RequireKey()
    {
        if (Faulted || key == null || Remaining == 0)
        {
            Lock();
            throw new InvalidOperationException();
        }
        return key;
    }

    internal IReadOnlyList<Row> List()
    {
        var current = RequireKey();
        var rows = new List<Row>();
        foreach (var e in data!.Entries.Where(e => !Expired(e)))
        {
            var bytes = new byte[e.Name.Length - NonceSize - TagSize];
            try
            {
                Open(current, e.Name, Binding(e.Id, e.Expires, 1), bytes);
                rows.Add(new Row(e.Id, Encoding.UTF8.GetString(bytes), e.Expires));
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        return rows;
    }

    internal Guid Save(string title, ReadOnlySpan<byte> password, long seconds, Guid? existing = null)
    {
        var current = RequireKey();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 72 || title.Any(char.IsControl) ||
            seconds is < 0 or > MaxSeconds || password.Length % 2 != 0 || !SafeLine(MemoryMarshal.Cast<byte, char>(password)))
            throw new ArgumentException();
        if (existing == null && data!.Entries.Length >= Limit) throw new InvalidOperationException();
        if (existing != null && !data!.Entries.Any(x => x.Id == existing && !Expired(x))) throw new InvalidOperationException();
        Guid id = existing ?? Guid.NewGuid();
        long expires = seconds == 0 ? 0 : time.GetUtcNow().AddSeconds(seconds).UtcTicks;
        byte[] name = Encoding.UTF8.GetBytes(title.Trim());
        try
        {
            var entry = new Entry(id, expires, Seal(current, name, Binding(id, expires, 1)),
                Seal(current, password, Binding(id, expires, 2)));
            Write(data! with { Entries = [entry, ..data!.Entries.Where(x => x.Id != id && !Expired(x))] });
            return id;
        }
        finally { CryptographicOperations.ZeroMemory(name); }
    }

    internal static bool SafeLine(ReadOnlySpan<char> value)
    {
        if (value.Length is < 1 or > SecretLimit) return false;
        foreach (char c in value) if (char.IsControl(c) || c is '\u2028' or '\u2029') return false;
        return true;
    }

    internal void Use(Guid id, ReadOnlySpanAction action)
    {
        var current = RequireKey();
        var e = data!.Entries.Single(x => x.Id == id && !Expired(x));
        var plain = GC.AllocateArray<byte>(e.Secret.Length - NonceSize - TagSize, pinned: true);
        try
        {
            Open(current, e.Secret, Binding(e.Id, e.Expires, 2), plain);
            if (Expired(e)) throw new InvalidOperationException();
            action(plain);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal delegate void ReadOnlySpanAction(ReadOnlySpan<byte> secret);

    internal void Delete(Guid id)
    {
        RequireKey();
        Write(data! with { Entries = data!.Entries.Where(e => e.Id != id).ToArray() });
    }

    public void Dispose() => Lock();
}
