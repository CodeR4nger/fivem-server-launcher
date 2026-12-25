using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace FiveMServerLauncher.Service;

/// <summary>One item of a backup: files under a common root, by their path relative to it.</summary>
public sealed record BackupSource(string Item, string Root, IReadOnlyList<string> Files);

/// <summary>A backup on disk and the items it holds.</summary>
public sealed record FiveMBackup(string Path, DateTimeOffset CreatedAt, IReadOnlyList<string> Items);

/// <summary>A backup could not be made, or cannot be trusted. Nothing was changed.</summary>
public sealed class FiveMBackupException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Zip backups of FiveM data that cannot be downloaded again. A backup exists only once it has
/// been read back and matched against its sources, and an item comes out whole or not at all:
/// the manifest lists every file with its hash, and only those files are ever unpacked.
/// </summary>
public sealed class FiveMBackupStore(string directory, TimeProvider? timeProvider = null)
{
    private const int KeptBackups = 5;
    private const string ManifestName = "manifest.json";

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Writes and verifies a backup, then drops all but the newest five.
    /// <paramref name="keep"/> is never dropped (the backup about to be restored).
    /// </summary>
    /// <exception cref="FiveMBackupException">No backup was made and no old one was dropped.</exception>
    public FiveMBackup Create(IReadOnlyList<BackupSource> sources, FiveMBackup? keep = null)
    {
        if (sources.Count == 0 || sources.Any(source => source.Files.Count == 0))
        {
            throw new FiveMBackupException("There is nothing to back up.");
        }

        var backup = Guard("The backup could not be written.", () => WriteVerified(sources));
        Prune(keep);
        return backup;
    }

    /// <summary>The usable backups, newest first. Anything else in the folder is skipped.</summary>
    public IReadOnlyList<FiveMBackup> List()
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.GetFiles(directory, "*.zip")
            .Select(TryDescribe)
            .OfType<FiveMBackup>()
            .OrderByDescending(backup => backup.CreatedAt)
            .ThenByDescending(backup => backup.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Unpacks one item into <paramref name="target"/>, a folder that must not exist yet.
    /// </summary>
    /// <exception cref="FiveMBackupException">The backup is damaged or edited; no target is left.</exception>
    public void Extract(FiveMBackup backup, string item, string target)
    {
        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new FiveMBackupException("The folder to unpack into already exists.");
        }

        Guard("The backup is damaged.", () =>
        {
            try
            {
                using var zip = ZipFile.OpenRead(backup.Path);
                var saved = ReadManifest(zip).Items.Single(candidate => candidate.Item == item);
                Directory.CreateDirectory(target);

                foreach (var file in saved.Files)
                {
                    ExtractFile(zip, item, file, target);
                }

                return true;
            }
            catch
            {
                if (Directory.Exists(target))
                {
                    Directory.Delete(target, recursive: true);
                }

                throw;
            }
        });
    }

    private FiveMBackup WriteVerified(IReadOnlyList<BackupSource> sources)
    {
        Directory.CreateDirectory(directory);
        var now = _timeProvider.GetLocalNow();
        var path = FreePath(now);
        var partial = path + ".partial";

        try
        {
            Write(partial, sources, now);
            Verify(partial);
            File.Move(partial, path);
        }
        finally
        {
            // Gone already when it became the backup.
            File.Delete(partial);
        }

        return new FiveMBackup(path, now, sources.Select(source => source.Item).ToList());
    }

    private string FreePath(DateTimeOffset now)
    {
        var name = now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(directory, name + ".zip");

        for (var copy = 2; File.Exists(path); copy++)
        {
            path = Path.Combine(directory, $"{name} ({copy}).zip");
        }

        return path;
    }

    private static void Write(string path, IReadOnlyList<BackupSource> sources, DateTimeOffset now)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var items = sources
            .Select(source => new ManifestItem(source.Item, source.Files.Select(file => AddFile(zip, source, file)).ToList()))
            .ToList();

        using var manifest = zip.CreateEntry(ManifestName).Open();
        JsonSerializer.Serialize(manifest, new Manifest(now, items));
    }

    private static ManifestFile AddFile(ZipArchive zip, BackupSource source, string file)
    {
        var name = file.Replace('\\', '/');
        using var input = new FileStream(Path.Combine(source.Root, file), FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = zip.CreateEntry(EntryName(source.Item, name), CompressionLevel.Fastest).Open();

        return new ManifestFile(name, CopyHashing(input, output));
    }

    // Reads every file back out of the finished zip.
    private static void Verify(string path)
    {
        using var zip = ZipFile.OpenRead(path);

        foreach (var item in ReadManifest(zip).Items)
        {
            foreach (var file in item.Files)
            {
                using var stream = Entry(zip, item.Item, file).Open();
                RequireHash(file, CopyHashing(stream, Stream.Null));
            }
        }
    }

    private static void ExtractFile(ZipArchive zip, string item, ManifestFile file, string target)
    {
        var path = SafePath(target, file.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        using var input = Entry(zip, item, file).Open();
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        RequireHash(file, CopyHashing(input, output));
    }

    // The manifest is a file anyone can edit: a path must stay under the target, and may not
    // name a drive or an alternate stream.
    private static string SafePath(string target, string file)
    {
        var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        var path = file.Contains(':') ? null : Path.GetFullPath(Path.Combine(root, file));

        return path is not null && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            ? path
            : throw new InvalidDataException($"The backup names a file outside its folder: {file}");
    }

    private static ZipArchiveEntry Entry(ZipArchive zip, string item, ManifestFile file) =>
        zip.GetEntry(EntryName(item, file.Path))
        ?? throw new InvalidDataException($"The backup lacks {file.Path}");

    private static string EntryName(string item, string file) => $"{item}/{file}";

    private static void RequireHash(ManifestFile file, string actual)
    {
        if (!string.Equals(file.Sha256, actual, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The backup's copy of {file.Path} is not the original");
        }
    }

    private static string CopyHashing(Stream input, Stream output)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];

        for (int read; (read = input.Read(buffer)) > 0;)
        {
            hash.AppendData(buffer, 0, read);
            output.Write(buffer, 0, read);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static FiveMBackup? TryDescribe(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var manifest = ReadManifest(zip);
            return new FiveMBackup(path, manifest.CreatedAt, manifest.Items.Select(item => item.Item).ToList());
        }
        catch (Exception exception) when (IsBackupFault(exception))
        {
            return null;
        }
    }

    private static Manifest ReadManifest(ZipArchive zip)
    {
        using var stream = zip.GetEntry(ManifestName)?.Open()
                           ?? throw new InvalidDataException("Not a FiveM data backup");
        var manifest = JsonSerializer.Deserialize<Manifest>(stream);

        return manifest?.Items is { Count: > 0 } items && items.All(item => item is { Item: not null, Files: not null })
            ? manifest
            : throw new InvalidDataException("The backup's manifest is not usable");
    }

    // Best effort: a backup that cannot be dropped only takes space. Only files List vouches for
    // are ever dropped, so another zip in the folder is safe.
    private void Prune(FiveMBackup? keep)
    {
        var backups = List();
        var droppable = backups.Where(backup => backup.Path != keep?.Path).ToList();
        var kept = KeptBackups - (backups.Count - droppable.Count);

        foreach (var backup in droppable.Skip(kept))
        {
            try
            {
                File.Delete(backup.Path);
            }
            catch (Exception exception) when (IsBackupFault(exception))
            {
            }
        }
    }

    private static T Guard<T>(string failure, Func<T> work)
    {
        try
        {
            return work();
        }
        catch (Exception exception) when (IsBackupFault(exception))
        {
            throw new FiveMBackupException(failure, exception);
        }
    }

    // InvalidOperationException: the manifest does not list the item (Single). ArgumentException
    // and NotSupportedException: an edited path Windows cannot express.
    private static bool IsBackupFault(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or InvalidOperationException or ArgumentException or NotSupportedException;

    private sealed record Manifest(DateTimeOffset CreatedAt, IReadOnlyList<ManifestItem> Items);

    private sealed record ManifestItem(string Item, IReadOnlyList<ManifestFile> Files);

    private sealed record ManifestFile(string Path, string Sha256);
}
