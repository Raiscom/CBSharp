using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CBSharp;

internal sealed class LibraryStore(string folder)
{
    internal string Folder { get; } = Path.GetFullPath(folder);
    internal string FileName => Path.Combine(Folder, "library.json");
    internal string Backup => FileName + ".bak";
    private const int MaxBytes = 32 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException;

    // Nothing has been saved yet, so this is the first start for this user.
    internal bool IsNew => !File.Exists(FileName) && !File.Exists(Backup);

    internal Library Load(out string? warning, UiLanguage firstLanguage = UiLanguage.Russian)
    {
        warning = null;
        Directory.CreateDirectory(Folder);
        if (IsNew)
        {
            var starter = Samples.Create(firstLanguage);
            Save(starter);
            return starter;
        }

        Library loaded;
        try { loaded = Read(FileName); }
        catch (Exception ex) when (IsFileError(ex) && File.Exists(Backup))
        {
            var original = Read(Backup);
            var restored = Samples.Localize(original, original.Language);
            if (File.Exists(FileName))
                File.Move(FileName, FileName + "." + Guid.NewGuid().ToString("N") + ".damaged");
            Save(restored);
            warning = restored.Language == UiLanguage.English ? "Library restored from backup. Check your recent edits."
                : "Библиотека восстановлена из резервной копии. Проверьте последние изменения.";
            return restored;
        }
        var current = Samples.Localize(loaded, loaded.Language);
        if (!ReferenceEquals(current, loaded)) Save(current);
        return current;
    }

    internal static Library Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is 0 or > MaxBytes)
            throw new InvalidDataException(Ui.T("Файл пуст или больше 32 МБ.", "File is empty or larger than 32 MB."));
        var library = JsonSerializer.Deserialize<Library>(stream, Options)
            ?? throw new InvalidDataException(Ui.T("Пустая библиотека.", "Empty library."));
        library.Validate();
        return library;
    }

    internal void Save(Library library) => Write(FileName, library, Backup);

    internal void Export(string path, Library library)
    {
        var full = Path.GetFullPath(path);
        if (string.Equals(full, FileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(full, Backup, StringComparison.OrdinalIgnoreCase)
            || string.Equals(full, Path.Combine(Folder, "vault.cbv"), StringComparison.OrdinalIgnoreCase)
            || string.Equals(full, Path.Combine(Folder, "vault.cbv.bak"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Ui.T("Выберите отдельный файл для экспорта.", "Choose a separate file for the export."));
        Write(full, library, null);
    }

    private static void Write(string path, Library library, string? backup)
    {
        library.Validate();
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, library, Options);
                if (stream.Length > MaxBytes)
                    throw new InvalidDataException(Ui.T("Размер библиотеки превышает 32 МБ.", "The library exceeds 32 MB."));
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, backup);
            else File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
