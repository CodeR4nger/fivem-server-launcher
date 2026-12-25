using System.IO;
using FiveMServerLauncher.Domain;

namespace FiveMServerLauncher.Service;

/// <summary>
/// Where FiveM Legacy keeps each kind of data: the allowlist of everything the launcher may
/// measure, clear, back up or restore.
/// </summary>
/// <param name="data">The <c>data</c> folder of FiveM.app.</param>
/// <param name="roaming">The <c>%appdata%\CitizenFX</c> folder.</param>
internal sealed class FiveMDataLayout(string data, string roaming)
{
    public const string TrashFolderName = "cfxlauncher-trash";

    // The second client (-cl2) keeps copies of some folders under the same name plus this.
    private const string SecondClient = "-cl2";

    private static readonly string[] BrowserCacheFolders =
    [
        "Cache", "Code Cache", "GPUCache", "GrShaderCache", "ShaderCache", "GraphiteDawnCache", "component_crx_cache"
    ];

    public string ConfigPath => Path.Combine(roaming, "fivem.cfg");

    // One per root: a folder can only be moved in one step within its own drive.
    public IReadOnlyList<string> Trashes => [Path.Combine(data, TrashFolderName), Path.Combine(roaming, TrashFolderName)];

    public string TrashFor(string path) =>
        path.StartsWith(roaming + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? Trashes[1] : Trashes[0];

    /// <summary>The lines of <see cref="ConfigPath"/> an option stands for; null when it is files.</summary>
    public static FiveMConfigLines? ConfigLinesOf(FiveMDataOption option) => option switch
    {
        FiveMDataOption.Keybinds => FiveMConfigLines.Keybinds,
        FiveMDataOption.FiveMSettings => FiveMConfigLines.Settings,
        _ => null
    };

    /// <summary>The folders and files an option removes whole.</summary>
    public IReadOnlyList<string> PathsOf(FiveMDataOption option) => option switch
    {
        FiveMDataOption.ServerCache => ServerCaches(),
        FiveMDataOption.FiveMCache => [Path.Combine(data, "cache")],
        FiveMDataOption.BrowserCache => BrowserCaches(),
        FiveMDataOption.Logs => [Path.Combine(AppDirectory, "logs")],
        FiveMDataOption.CrashReports => [Path.Combine(AppDirectory, "crashes")],
        FiveMDataOption.BrowserData => [BrowserStorage()],
        FiveMDataOption.Keybinds or FiveMDataOption.FiveMSettings => [],
        FiveMDataOption.GraphicsSettings => [Path.Combine(roaming, "gta5_settings.xml")],
        FiveMDataOption.SavedServerData => [Path.Combine(roaming, "kvs")],
        FiveMDataOption.SecondClientServerCache => ServerCaches(SecondClient),
        FiveMDataOption.SecondClientBrowserCache => BrowserCaches(SecondClient),
        FiveMDataOption.SecondClientBrowserData => [BrowserStorage(SecondClient)],
        FiveMDataOption.SecondClientSavedServerData => [Path.Combine(roaming, "kvs_cl2")],
        _ => throw new ArgumentOutOfRangeException(nameof(option), option, null)
    };

    /// <summary>
    /// What an option is measured and backed up without: the browser's cache is an option of its
    /// own, and there is no point in keeping a copy of it.
    /// </summary>
    public IReadOnlyList<string> CachesInside(FiveMDataOption option) => option switch
    {
        FiveMDataOption.BrowserData => BrowserCaches(),
        FiveMDataOption.SecondClientBrowserData => BrowserCaches(SecondClient),
        _ => []
    };

    private string AppDirectory => Path.GetDirectoryName(data)!;

    private string BrowserStorage(string client = "") => Path.Combine(data, "nui-storage" + client);

    private string[] ServerCaches(string client = "") =>
        [Path.Combine(data, "server-cache" + client), Path.Combine(data, "server-cache-priv" + client)];

    private string[] BrowserCaches(string client = "") =>
        BrowserProfiles(BrowserStorage(client))
            .SelectMany(profile => BrowserCacheFolders.Select(name => Path.Combine(profile, name)))
            .ToArray();

    // The browser keeps one profile at the root, a default one and one per server.
    private static string[] BrowserProfiles(string storage)
    {
        if (!Directory.Exists(storage) || FileTree.IsLink(storage))
        {
            return [];
        }

        return
        [
            storage,
            .. Directory.GetDirectories(storage)
                .Where(folder => Path.GetFileName(folder) is var name
                    && (name == "Default" || name.StartsWith("context-", StringComparison.Ordinal))
                    && !FileTree.IsLink(folder))
        ];
    }
}
