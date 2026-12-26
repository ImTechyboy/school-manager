using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SchoolManager.Data.Backup;

/// <summary>Why a backup could not be made or used.</summary>
public enum BackupProblem
{
    CouldNotSave,
    Damaged,
    CouldNotRead,
    CouldNotRestore,
    NotPutBack,

    /// <summary>Practice data is never backed up, and never becomes a school (RULE-43).</summary>
    Practice,
}

/// <summary>A backup problem the user can be told about. It carries only the plain message, never a path.</summary>
public sealed class BackupException(BackupProblem problem) : Exception(MessageFor(problem))
{
    public BackupProblem Problem { get; } = problem;

    private static string MessageFor(BackupProblem problem) => problem switch
    {
        BackupProblem.CouldNotSave => "The backup could not be saved. Check that the disk is connected, has free space "
            + "and is not read-only, then try again.",
        BackupProblem.Damaged => "This backup is damaged and cannot be used. Your current data has not changed.",
        BackupProblem.CouldNotRead => "The backup file could not be read. Check that the disk is connected, then try again.",
        BackupProblem.CouldNotRestore => "The backup could not be restored. Your current data has not changed.",
        BackupProblem.NotPutBack => "The last restore did not finish, and your earlier data could not be put back yet. "
            + "Do not delete any files. Restart the PC and open School Manager again. If this keeps happening, ask for help.",
        BackupProblem.Practice => "This is practice data. It cannot be backed up or restored as a school.",
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };
}

/// <summary>The two protected key copies, each as the exact text of its file (DEC-18).</summary>
internal sealed record KeyCopies(string Password, string Recovery);

/// <summary><c>about.json</c>: what the backup holds.</summary>
internal sealed record BackupAbout(string SchoolName, string Date, string AppVersion, int DatabaseVersion, string Sha256);

/// <summary>
/// The <c>.smbackup</c> file: a zip of the locked database, the key copies and a description
/// (ARCHITECTURE.md section 6).
/// </summary>
internal static class BackupFile
{
    public const string Extension = ".smbackup";

    private const string DatabaseEntry = "school.db";
    private const string KeysEntry = "keys.json";
    private const string AboutEntry = "about.json";

    // Both text files are tiny. A larger one is not ours.
    private const int LargestText = 64 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    /// <summary>Writes a new file and waits until it is really on the disk.</summary>
    public static void Write(string path, string database, KeyCopies keys, BackupAbout about)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            // A locked database looks random, so squeezing it would only waste time.
            using (var from = File.OpenRead(database))
            using (var to = zip.CreateEntry(DatabaseEntry, CompressionLevel.NoCompression).Open())
            {
                from.CopyTo(to);
            }

            Add(zip, KeysEntry, JsonSerializer.Serialize(keys, Json));
            Add(zip, AboutEntry, JsonSerializer.Serialize(about, Json));
        }

        file.Flush(flushToDisk: true);
    }

    public static (KeyCopies Keys, BackupAbout About) ReadTexts(string path) => Reading(path, zip =>
    (
        JsonSerializer.Deserialize<KeyCopies>(Text(zip, KeysEntry), Json) ?? throw Damaged(),
        JsonSerializer.Deserialize<BackupAbout>(Text(zip, AboutEntry), Json) ?? throw Damaged()
    ));

    /// <summary>Copies the database out to a new file and checks its fingerprint.</summary>
    public static void ExtractDatabase(string path, string destination, string sha256)
    {
        Reading(path, zip =>
        {
            var entry = zip.GetEntry(DatabaseEntry) ?? throw Damaged();
            using var from = entry.Open();
            using var to = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            from.CopyTo(to);
            to.Flush(flushToDisk: true);
            return true;
        });

        if (Fingerprint(destination) != sha256)
        {
            throw Damaged();
        }
    }

    public static string Fingerprint(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static T Reading<T>(string path, Func<ZipArchive, T> read)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return read(zip);
        }
        catch (Exception error) when (error is InvalidDataException or JsonException or NotSupportedException)
        {
            throw Damaged();
        }
    }

    private static BackupException Damaged() => new(BackupProblem.Damaged);

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(Encoding.UTF8.GetBytes(text));
    }

    // The zip library does not compare a file's checksum when it reads, so it is done here (BUG-056).
    private static string Text(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);

        if (entry is null || entry.Length > LargestText)
        {
            throw Damaged();
        }

        using var stream = entry.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var read = bytes.ToArray();

        return Crc32(read) == entry.Crc32 ? Encoding.UTF8.GetString(read) : throw Damaged();
    }

    // The checksum that zip files use.
    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        var crc = uint.MaxValue;

        foreach (var value in bytes)
        {
            crc ^= value;

            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ (0xEDB88320u & (0u - (crc & 1)));
            }
        }

        return ~crc;
    }
}
