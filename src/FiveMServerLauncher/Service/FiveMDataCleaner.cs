using System.IO;
using FiveMServerLauncher.Core;
using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Domain;

namespace FiveMServerLauncher.Service;

/// <param name="IsFiveMRunning">The clean was refused before anything was touched.</param>
/// <param name="BytesFreed">What was really deleted.</param>
/// <param name="Incomplete">The options with something left behind.</param>
/// <param name="IsBackedUp">A backup was made first.</param>
public sealed record CleanResult(
    bool IsFiveMRunning,
    long BytesFreed,
    IReadOnlyList<FiveMDataOption> Incomplete,
    bool IsBackedUp = false);

/// <param name="IsFiveMRunning">The restore was refused before anything was touched.</param>
/// <param name="Incomplete">The options that were left as they were.</param>
public sealed record RestoreResult(bool IsFiveMRunning, IReadOnlyList<FiveMDataOption> Incomplete);

/// <summary>A backup and the options it can bring back.</summary>
public sealed record FiveMDataBackup(FiveMBackup Backup, IReadOnlyList<FiveMDataOption> Options);

public interface IFiveMDataCleaner
{
    /// <summary>The bytes of every option (0 = nothing to clear); null when FiveM is not found.</summary>
    Task<IReadOnlyDictionary<FiveMDataOption, long>?> MeasureAsync();

    /// <summary>
    /// Deletes the options, reporting the bytes freed so far. Those that need a backup are
    /// backed up first.
    /// </summary>
    /// <exception cref="FiveMBackupException">The backup failed; nothing was changed.</exception>
    Task<CleanResult> ClearAsync(
        IReadOnlyCollection<FiveMDataOption> options,
        IProgress<long>? progress = null);

    /// <summary>The backups that can be restored, newest first.</summary>
    Task<IReadOnlyList<FiveMDataBackup>> ListBackupsAsync();

    /// <summary>Puts everything in a backup back, after backing up what it replaces.</summary>
    /// <exception cref="FiveMBackupException">A backup is damaged or could not be made; nothing was changed.</exception>
    Task<RestoreResult> RestoreAsync(FiveMDataBackup backup);
}

/// <summary>
/// Measures, clears and restores FiveM Legacy data. It only ever touches what
/// <see cref="FiveMDataLayout"/> names. A folder is moved aside in one step and deleted from
/// there, so FiveM never finds a half-emptied one, a folder in use stays whole, and a clean cut
/// short is finished by the next one.
/// </summary>
/// <param name="roamingDirectory">The <c>%appdata%\CitizenFX</c> folder.</param>
public sealed class FiveMDataCleaner(
    IClientInstallLocator installLocator,
    Func<bool> isFiveMRunning,
    string roamingDirectory,
    FiveMBackupStore backups) : IFiveMDataCleaner
{
    public const string TrashFolderName = FiveMDataLayout.TrashFolderName;

    public async Task<IReadOnlyDictionary<FiveMDataOption, long>?> MeasureAsync()
    {
        if (await FindLayoutAsync() is not { } layout)
        {
            return null;
        }

        return await Task.Run(() =>
        {
            var sizes = Enum.GetValues<FiveMDataOption>()
                .ToDictionary(option => option, option => SizeOf(option, layout));

            // What an interrupted clean left is offered with the largest cache, so it is
            // visible and any clean removes it.
            sizes[FiveMDataOption.ServerCache] += layout.Trashes.Sum(FileTree.SizeOf);
            return sizes;
        });
    }

    public async Task<CleanResult> ClearAsync(
        IReadOnlyCollection<FiveMDataOption> options,
        IProgress<long>? progress = null)
    {
        if (await FindLayoutAsync() is not { } layout)
        {
            return new CleanResult(IsFiveMRunning: false, 0, options.ToArray());
        }

        return await Task.Run(() => Clear(options, layout, progress));
    }

    public Task<IReadOnlyList<FiveMDataBackup>> ListBackupsAsync() =>
        Task.Run<IReadOnlyList<FiveMDataBackup>>(() => backups.List()
            .Select(backup => new FiveMDataBackup(backup, backup.Items.Select(ToOption).OfType<FiveMDataOption>().ToArray()))
            .Where(backup => backup.Options.Count > 0)
            .ToArray());

    public async Task<RestoreResult> RestoreAsync(FiveMDataBackup backup)
    {
        if (await FindLayoutAsync() is not { } layout)
        {
            return new RestoreResult(IsFiveMRunning: false, backup.Options);
        }

        return await Task.Run(() => Restore(backup, layout));
    }

    private CleanResult Clear(IReadOnlyCollection<FiveMDataOption> options, FiveMDataLayout layout, IProgress<long>? progress)
    {
        if (isFiveMRunning())
        {
            return new CleanResult(IsFiveMRunning: true, 0, []);
        }

        var isBackedUp = BackUp(options.Where(option => option.NeedsBackup()), layout);
        long freed = 0;

        void Freed(long bytes)
        {
            freed += bytes;
            progress?.Report(freed);
        }

        EmptyTrash(layout, Freed);
        var incomplete = options.Where(option => !TryClear(option, layout, Freed)).ToArray();
        EmptyTrash(layout, Freed);

        return new CleanResult(IsFiveMRunning: false, freed, incomplete, isBackedUp);
    }

    private bool TryClear(FiveMDataOption option, FiveMDataLayout layout, Action<long> freed)
    {
        if (FiveMDataLayout.ConfigLinesOf(option) is { } lines)
        {
            return TryRewriteConfig(layout, config => FiveMConfigFile.Remove(config, lines), freed);
        }

        var isComplete = true;

        foreach (var path in layout.PathsOf(option))
        {
            // Listed before the move: they are found by looking at the folder.
            var caches = layout.CachesInside(option);

            if (!FileTree.Exists(path))
            {
                continue;
            }

            if (TryMoveAside(path, layout) is not { } moved)
            {
                isComplete = false;
                continue;
            }

            KeepCaches(caches, moved, path);
            isComplete &= FileTree.TryDelete(moved, freed);
        }

        return isComplete;
    }

    // The browser's cache is an option of its own, so it goes back when its folder is cleared or
    // replaced. Best effort: a cache that cannot be moved is only downloaded again.
    private static void KeepCaches(IReadOnlyList<string> caches, string movedFolder, string folder)
    {
        foreach (var cache in caches)
        {
            var moved = Path.Combine(movedFolder, Path.GetRelativePath(folder, cache));

            try
            {
                if (Directory.Exists(moved))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                    Directory.Move(moved, cache);
                }
            }
            catch (Exception exception) when (FileTree.IsFault(exception))
            {
            }
        }
    }

    private RestoreResult Restore(FiveMDataBackup backup, FiveMDataLayout layout)
    {
        if (isFiveMRunning())
        {
            return new RestoreResult(IsFiveMRunning: true, []);
        }

        EmptyTrash(layout);

        try
        {
            // Everything is unpacked and checked before anything is replaced.
            var unpacked = backup.Options.ToDictionary(option => option, option => Unpack(backup, option, layout));
            BackUp(backup.Options, layout, keep: backup.Backup);

            return new RestoreResult(
                IsFiveMRunning: false,
                backup.Options.Where(option => !TryPutBack(option, unpacked[option], layout)).ToArray());
        }
        finally
        {
            EmptyTrash(layout);
        }
    }

    // Unpacked beside its final place, so putting it there is one move.
    private string Unpack(FiveMDataBackup backup, FiveMDataOption option, FiveMDataLayout layout)
    {
        var trash = layout.TrashFor(layout.PathsOf(option).FirstOrDefault(layout.ConfigPath));
        var folder = Path.Combine(trash, Guid.NewGuid().ToString("N"));
        backups.Extract(backup.Backup, option.ToString(), folder);
        return folder;
    }

    private bool TryPutBack(FiveMDataOption option, string unpacked, FiveMDataLayout layout)
    {
        if (FiveMDataLayout.ConfigLinesOf(option) is { } lines)
        {
            var saved = Path.Combine(unpacked, Path.GetFileName(layout.ConfigPath));
            return TryRewriteConfig(layout, config => FiveMConfigFile.Replace(config, File.ReadAllBytes(saved), lines));
        }

        var target = layout.PathsOf(option).Single();
        var source = option == FiveMDataOption.GraphicsSettings
            ? Path.Combine(unpacked, Path.GetFileName(target))
            : unpacked;
        var caches = layout.CachesInside(option);
        string? replaced = null;

        if (FileTree.Exists(target) && (replaced = TryMoveAside(target, layout)) is null)
        {
            return false;
        }

        try
        {
            FileTree.Move(source, target);
        }
        catch (Exception exception) when (FileTree.IsFault(exception))
        {
            if (replaced is not null)
            {
                TryMoveBack(replaced, target);
            }

            return false;
        }

        if (replaced is not null)
        {
            KeepCaches(caches, replaced, target);
        }

        return true;
    }

    // It fails when FiveM started this very moment and made its folder again. What was there is
    // then in the backup taken just before.
    private static void TryMoveBack(string replaced, string target)
    {
        try
        {
            FileTree.Move(replaced, target);
        }
        catch (Exception exception) when (FileTree.IsFault(exception))
        {
        }
    }

    /// <summary>Backs up what exists of the options; false when there was nothing to back up.</summary>
    private bool BackUp(IEnumerable<FiveMDataOption> options, FiveMDataLayout layout, FiveMBackup? keep = null)
    {
        try
        {
            var sources = options.Select(option => SourceOf(option, layout)).OfType<BackupSource>().ToArray();

            if (sources.Length == 0)
            {
                return false;
            }

            backups.Create(sources, keep);
            return true;
        }
        catch (Exception exception) when (FileTree.IsFault(exception))
        {
            throw new FiveMBackupException("The data to back up could not be read.", exception);
        }
    }

    // Null when there is nothing to save. A link is left alone by a clean, so it needs no copy.
    private static BackupSource? SourceOf(FiveMDataOption option, FiveMDataLayout layout)
    {
        var path = FiveMDataLayout.ConfigLinesOf(option) is null ? layout.PathsOf(option).Single() : layout.ConfigPath;

        if (!FileTree.Exists(path) || FileTree.IsOrHoldsLink(path))
        {
            return null;
        }

        var root = File.Exists(path) ? Path.GetDirectoryName(path)! : path;
        var caches = layout.CachesInside(option).Select(cache => cache + Path.DirectorySeparatorChar).ToArray();
        var files = FileTree.FilesOf(path, strict: true)
            .Select(file => file.FullName)
            .Where(file => !caches.Any(cache => file.StartsWith(cache, StringComparison.OrdinalIgnoreCase)))
            .Select(file => Path.GetRelativePath(root, file))
            .ToArray();

        return files.Length == 0 ? null : new BackupSource(option.ToString(), root, files);
    }

    private static FiveMDataOption? ToOption(string item) =>
        Enum.TryParse<FiveMDataOption>(item, out var option) && Enum.IsDefined(option) && option.NeedsBackup()
            ? option
            : null;

    private bool TryRewriteConfig(FiveMDataLayout layout, Func<byte[], byte[]> rewrite, Action<long>? freed = null)
    {
        try
        {
            var exists = File.Exists(layout.ConfigPath);

            if ((exists && FileTree.IsLink(layout.ConfigPath)) || isFiveMRunning())
            {
                return false;
            }

            var config = exists ? File.ReadAllBytes(layout.ConfigPath) : [];
            var rewritten = rewrite(config);

            if (!rewritten.AsSpan().SequenceEqual(config))
            {
                AtomicFile.WriteAllBytes(layout.ConfigPath, rewritten);
                freed?.Invoke(config.Length - rewritten.Length);
            }

            return true;
        }
        catch (Exception exception) when (FileTree.IsFault(exception))
        {
            return false;
        }
    }

    private async Task<FiveMDataLayout?> FindLayoutAsync()
    {
        if (await installLocator.GetInstallDirectoryAsync(GameClient.FiveM) is not { } installDirectory)
        {
            return null;
        }

        var data = Path.Combine(Path.GetFullPath(installDirectory), "data");
        return Directory.Exists(data) && !FileTree.IsLink(data)
            ? new FiveMDataLayout(data, Path.GetFullPath(roamingDirectory))
            : null;
    }

    private static long SizeOf(FiveMDataOption option, FiveMDataLayout layout) =>
        FiveMDataLayout.ConfigLinesOf(option) is { } lines
            ? ConfigSizeOf(layout.ConfigPath, lines)
            : layout.PathsOf(option).Sum(FileTree.SizeOf) - layout.CachesInside(option).Sum(FileTree.SizeOf);

    private static long ConfigSizeOf(string path, FiveMConfigLines lines)
    {
        try
        {
            return File.Exists(path) ? FiveMConfigFile.SizeOf(File.ReadAllBytes(path), lines) : 0;
        }
        catch (Exception exception) when (FileTree.IsFault(exception))
        {
            return 0;
        }
    }

    // Null when it stays: it is or holds a link (a cache the user moved to another drive), a
    // file in it is in use, or FiveM started meanwhile.
    private string? TryMoveAside(string path, FiveMDataLayout layout)
    {
        try
        {
            if (FileTree.IsOrHoldsLink(path) || isFiveMRunning())
            {
                return null;
            }

            var trash = layout.TrashFor(path);
            Directory.CreateDirectory(trash);
            var moved = Path.Combine(trash, Guid.NewGuid().ToString("N"));
            FileTree.Move(path, moved);
            return moved;
        }
        catch (Exception exception) when (FileTree.IsFault(exception))
        {
            return null;
        }
    }

    private static void EmptyTrash(FiveMDataLayout layout, Action<long>? freed = null)
    {
        foreach (var trash in layout.Trashes)
        {
            FileTree.TryDelete(trash, freed);
        }
    }
}
