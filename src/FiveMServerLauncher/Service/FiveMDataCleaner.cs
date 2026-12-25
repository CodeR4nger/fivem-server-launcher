using System.IO;
using System.IO.Enumeration;
using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Domain;

namespace FiveMServerLauncher.Service;

/// <param name="IsFiveMRunning">The clean was refused before anything was touched.</param>
/// <param name="BytesFreed">What was really deleted.</param>
/// <param name="Incomplete">The options with something left behind.</param>
public sealed record CleanResult(
    bool IsFiveMRunning,
    long BytesFreed,
    IReadOnlyList<FiveMDataOption> Incomplete);

public interface IFiveMDataCleaner
{
    /// <summary>The bytes of every option (0 = nothing to clear); null when FiveM is not found.</summary>
    Task<IReadOnlyDictionary<FiveMDataOption, long>?> MeasureAsync();

    /// <summary>Deletes the options for good, reporting the bytes freed so far.</summary>
    Task<CleanResult> ClearAsync(
        IReadOnlyCollection<FiveMDataOption> options,
        IProgress<long>? progress = null);
}

/// <summary>
/// Measures and deletes FiveM Legacy caches. It only ever touches the folders
/// <see cref="FoldersOf"/> names. A folder is moved aside in one step and deleted from there,
/// so FiveM never finds a half-emptied cache, a folder in use stays whole, and a clean cut
/// short is finished by the next one.
/// </summary>
public sealed class FiveMDataCleaner(IClientInstallLocator installLocator, Func<bool> isFiveMRunning)
    : IFiveMDataCleaner
{
    public const string TrashFolderName = "cfxlauncher-trash";

    // The second client (-cl2) keeps copies of some folders under the same name plus this.
    private const string SecondClient = "-cl2";

    private static readonly string[] BrowserCacheFolders =
    [
        "Cache", "Code Cache", "GPUCache", "GrShaderCache", "ShaderCache", "GraphiteDawnCache", "component_crx_cache"
    ];

    public async Task<IReadOnlyDictionary<FiveMDataOption, long>?> MeasureAsync()
    {
        if (await FindDataDirectoryAsync() is not { } data)
        {
            return null;
        }

        return await Task.Run(() =>
        {
            var sizes = Enum.GetValues<FiveMDataOption>()
                .ToDictionary(option => option, option => FoldersOf(option, data).Sum(SizeOf));

            // What an interrupted clean left is offered with the largest cache, so it is
            // visible and any clean removes it.
            sizes[FiveMDataOption.ServerCache] += SizeOf(TrashOf(data));
            return sizes;
        });
    }

    public async Task<CleanResult> ClearAsync(
        IReadOnlyCollection<FiveMDataOption> options,
        IProgress<long>? progress = null)
    {
        if (await FindDataDirectoryAsync() is not { } data)
        {
            return new CleanResult(IsFiveMRunning: false, 0, options.ToArray());
        }

        return await Task.Run(() => Clear(options, data, progress));
    }

    private CleanResult Clear(IReadOnlyCollection<FiveMDataOption> options, string data, IProgress<long>? progress)
    {
        if (isFiveMRunning())
        {
            return new CleanResult(IsFiveMRunning: true, 0, []);
        }

        var trash = TrashOf(data);
        var incomplete = new List<FiveMDataOption>();
        long freed = 0;

        void Freed(long bytes)
        {
            freed += bytes;
            progress?.Report(freed);
        }

        DeleteTree(trash, Freed);

        foreach (var option in options)
        {
            var isComplete = true;

            foreach (var folder in FoldersOf(option, data))
            {
                isComplete &= !Directory.Exists(folder)
                              || (TryMoveAside(folder, trash) is { } moved && DeleteTree(moved, Freed));
            }

            if (!isComplete)
            {
                incomplete.Add(option);
            }
        }

        DeleteTree(trash, Freed);

        return new CleanResult(IsFiveMRunning: false, freed, incomplete);
    }

    private async Task<string?> FindDataDirectoryAsync()
    {
        if (await installLocator.GetInstallDirectoryAsync(GameClient.FiveM) is not { } installDirectory)
        {
            return null;
        }

        var data = Path.Combine(Path.GetFullPath(installDirectory), "data");
        return Directory.Exists(data) && !IsLink(data) ? data : null;
    }

    private static string TrashOf(string data) => Path.Combine(data, TrashFolderName);

    // The allowlist: nothing outside these folders is ever measured or deleted.
    private static IEnumerable<string> FoldersOf(FiveMDataOption option, string data) => option switch
    {
        FiveMDataOption.ServerCache => ServerCaches(data),
        FiveMDataOption.FiveMCache => [Path.Combine(data, "cache")],
        FiveMDataOption.BrowserCache => BrowserCaches(data),
        FiveMDataOption.Logs => [Path.Combine(AppDirectoryOf(data), "logs")],
        FiveMDataOption.CrashReports => [Path.Combine(AppDirectoryOf(data), "crashes")],
        FiveMDataOption.SecondClientServerCache => ServerCaches(data, SecondClient),
        FiveMDataOption.SecondClientBrowserCache => BrowserCaches(data, SecondClient),
        _ => throw new ArgumentOutOfRangeException(nameof(option), option, null)
    };

    private static string AppDirectoryOf(string data) => Path.GetDirectoryName(data)!;

    private static IEnumerable<string> ServerCaches(string data, string client = "") =>
        [Path.Combine(data, "server-cache" + client), Path.Combine(data, "server-cache-priv" + client)];

    private static IEnumerable<string> BrowserCaches(string data, string client = "") =>
        BrowserProfiles(Path.Combine(data, "nui-storage" + client))
            .SelectMany(profile => BrowserCacheFolders.Select(name => Path.Combine(profile, name)));

    // The browser keeps one profile at the root, a default one and one per server.
    private static List<string> BrowserProfiles(string storage)
    {
        if (!Directory.Exists(storage) || IsLink(storage))
        {
            return [];
        }

        return
        [
            storage,
            .. Directory.GetDirectories(storage)
                .Where(folder => Path.GetFileName(folder) is var name
                    && (name == "Default" || name.StartsWith("context-", StringComparison.Ordinal))
                    && !IsLink(folder))
        ];
    }

    // Null when the folder stays: it is or holds a link (a cache the user moved to another
    // drive), a file in it is in use, or FiveM started meanwhile.
    private string? TryMoveAside(string folder, string trash)
    {
        try
        {
            if (IsLink(folder) || ContainsLink(folder) || isFiveMRunning())
            {
                return null;
            }

            Directory.CreateDirectory(trash);
            var moved = Path.Combine(trash, Guid.NewGuid().ToString("N"));
            Directory.Move(folder, moved);
            return moved;
        }
        catch (Exception exception) when (IsFileFault(exception))
        {
            return null;
        }
    }

    // True when nothing is left of the folder. A file that cannot go does not stop the others.
    private static bool DeleteTree(string folder, Action<long> freed)
    {
        if (!Directory.Exists(folder))
        {
            return true;
        }

        try
        {
            foreach (var file in FilesOf(folder))
            {
                TryDelete(file, freed);
            }

            Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception exception) when (IsFileFault(exception))
        {
            return false;
        }
    }

    private static void TryDelete(FileInfo file, Action<long> freed)
    {
        try
        {
            var bytes = file.Length;

            if (file.IsReadOnly)
            {
                file.IsReadOnly = false;
            }

            file.Delete();
            freed(bytes);
        }
        catch (Exception exception) when (IsFileFault(exception))
        {
            // Left behind: deleting its folder fails, which reports the option.
        }
    }

    private static long SizeOf(string folder)
    {
        try
        {
            return Directory.Exists(folder) && !IsLink(folder) ? FilesOf(folder).Sum(file => file.Length) : 0;
        }
        catch (Exception exception) when (IsFileFault(exception))
        {
            return 0;
        }
    }

    // Skipping reparse points also keeps the recursion from following them.
    private static IEnumerable<FileInfo> FilesOf(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        });

    private static bool ContainsLink(string folder) =>
        new FileSystemEnumerable<bool>(
            folder,
            (ref FileSystemEntry entry) => IsLink(entry.Attributes),
            new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
        {
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !IsLink(entry.Attributes)
        }.Any(isLink => isLink);

    private static bool IsLink(string folder) => IsLink(File.GetAttributes(folder));

    private static bool IsLink(FileAttributes attributes) => attributes.HasFlag(FileAttributes.ReparsePoint);

    private static bool IsFileFault(Exception exception) =>
        exception is IOException or UnauthorizedAccessException;
}
