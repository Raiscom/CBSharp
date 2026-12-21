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

    private const int Iterations = 600_000, NonceSize = 12, TagSize = 16, Limit = 1024;
    internal const int SecretLimit = 512, MinimumMaster = 12;
    internal const long MaxSeconds = 31_536_000_000L;
    private static readonly byte[] Purpose = "CBSharp.Vault.v1"u8.ToArray();
    private readonly TimeProvider time;
    private readonly string path;
    private Document? data;
    private byte[]? key;
    private long sessionStart;
    private DateTimeOffset unlockedAt;
    internal int Failures => data?.Failures ?? 0;
    internal int EraseAfter => data?.EraseAfter ?? 0;
    internal bool Emptied => data?.Emptied == true;
    internal int WaitSeconds => (int)Math.Clamp(Math.Ceiling(((data?.RetryAt ?? 0) - time.GetUtcNow().UtcTicks)
        / (double)TimeSpan.TicksPerSecond), 0, int.MaxValue);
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
    private int generation;
    internal bool Exists => data != null;
    internal bool Unlocked => key != null;
    internal string FileName => path;
    internal bool Faulted { get; private set; }
    internal event Action? Changed;

    internal VaultStore(string folder, TimeProvider? clock = null)
    {
        time = clock ?? TimeProvider.System;
        path = Path.Combine(folder, "vault.cbv");
        try
        {
            if (File.Exists(path))
            {
                if (new FileInfo(path).Length is <= 0 or > 8_388_608) throw new InvalidDataException();
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), Purpose, DataProtectionScope.CurrentUser);
                try { data = JsonSerializer.Deserialize<Document>(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
                if (data is not { Version: 1, Salt.Length: 32, Check.Length: 28, Entries.Length: <= Limit }
                    || data.Failures is < 0 or > 10000 || data.RetryAt < 0 || !ValidLimit(data.EraseAfter)
                    || data.Entries.Any(e => e == null || e.Id == Guid.Empty || e.Expires < 0 ||
                    e.Expires > DateTime.MaxValue.Ticks || e.Name is not { Length: > 28 and <= 400 } ||
                    e.Secret is not { Length: > 28 and <= 1052 } || e.Secret.Length % 2 != 0)
                    || data.Entries.Select(e => e.Id).Distinct().Count() != data.Entries.Length)
                    throw new InvalidDataException();
                Tick();
            }
        }
        catch (Exception ex) when (IsError(ex)) { Faulted = true; }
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
            (!Exists && (pin ? password.Length is < 6 or > 12 : password.Length < MinimumMaster))) return false;
        int attempt = ++generation;
        byte[] salt = data?.Salt ?? RandomNumberGenerator.GetBytes(32);
        var input = Read(password);
        var derived = GC.AllocateArray<byte>(32, pinned: true);
        try
        {
            if (!Exists && pin && MemoryMarshal.Cast<byte, char>(input).IndexOfAnyExceptInRange('0', '9') >= 0) return false;
            await Task.Run(() => Rfc2898DeriveBytes.Pbkdf2(input, salt, derived, Iterations, HashAlgorithmName.SHA256));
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
                    Write(data with { Failures = 0, RetryAt = 0, Emptied = false });
            }
            key = derived;
            sessionStart = time.GetTimestamp();
            unlockedAt = time.GetUtcNow();
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(input);
            if (!ReferenceEquals(key, derived)) CryptographicOperations.ZeroMemory(derived);
        }
    }

    internal static int Cooldown(int failures) => failures < 3 ? 0 : Math.Min(300, 5 << Math.Min(6, failures - 3));

    private void RegisterFailure()
    {
        int count = Math.Min(10000, Failures + 1);
        int seconds = Cooldown(count);
        long retry = seconds == 0 ? 0 : time.GetUtcNow().AddSeconds(seconds).UtcTicks;
        bool wipe = EraseAfter > 0 && count >= EraseAfter && !Emptied;
        try
        {
            Write(data! with { Failures = count, RetryAt = retry, Emptied = wipe || Emptied,
                Entries = wipe ? [] : data!.Entries });
        }
        catch (Exception ex) when (IsError(ex)) { Faulted = true; Lock(); throw; }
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

    private void Write(Document next)
    {
        if (Faulted) throw new InvalidOperationException();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(next);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var protectedData = ProtectedData.Protect(content, Purpose, DataProtectionScope.CurrentUser);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(protectedData);
                stream.Flush(true);
            }
            File.Move(temporary, path, overwrite: data != null);
            data = next;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(content);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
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
        if (Faulted || data == null || !data.Entries.Any(Expired)) return;
        try { Write(data with { Entries = data.Entries.Where(e => !Expired(e)).ToArray() }); }
        catch (Exception ex) when (IsError(ex)) { Faulted = true; Lock(); throw; }
        Changed?.Invoke();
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
