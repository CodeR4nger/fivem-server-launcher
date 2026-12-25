namespace FiveMServerLauncher.Domain;

/// <summary>
/// The FiveM Legacy data the user can clear. Every kind must pass its check on a real install
/// before it is released (.scratch/fivem-cleanup/issues/01-safety-check.md). The names are
/// written into backups: never rename one that <see cref="FiveMDataOptions.NeedsBackup"/>.
/// </summary>
public enum FiveMDataOption
{
    /// <summary>Files downloaded from servers; downloaded again on the next join.</summary>
    ServerCache,

    /// <summary>FiveM's own cache; rebuilt on the next start.</summary>
    FiveMCache,

    /// <summary>The in-game browser's cache; cookies and saved page data are not part of it.</summary>
    BrowserCache,

    /// <summary>Log files; both clients write here.</summary>
    Logs,

    /// <summary>Crash dumps and their reports; both clients write here.</summary>
    CrashReports,

    /// <summary>The in-game browser's logins, cookies and saved page data. Its cache goes too.</summary>
    BrowserData,

    /// <summary>Keys bound to server commands; a server's own defaults apply again without them.</summary>
    Keybinds,

    /// <summary>FiveM's saved options.</summary>
    FiveMSettings,

    /// <summary>FiveM's graphics options.</summary>
    GraphicsSettings,

    /// <summary>What servers saved on this PC (KVP). RedM keeps its own in the same place.</summary>
    SavedServerData,

    /// <summary>The second client's (<c>-cl2</c>) own server cache.</summary>
    SecondClientServerCache,

    /// <summary>The second client's own in-game browser cache.</summary>
    SecondClientBrowserCache,

    /// <summary>The second client's own logins, cookies and saved page data.</summary>
    SecondClientBrowserData,

    /// <summary>What servers saved for the second client (KVP).</summary>
    SecondClientSavedServerData
}

public static class FiveMDataOptions
{
    /// <summary>True for data that cannot be downloaded or rebuilt: it is backed up before it goes.</summary>
    public static bool NeedsBackup(this FiveMDataOption option) => option is
        FiveMDataOption.BrowserData or FiveMDataOption.Keybinds or FiveMDataOption.FiveMSettings
        or FiveMDataOption.GraphicsSettings or FiveMDataOption.SavedServerData
        or FiveMDataOption.SecondClientBrowserData or FiveMDataOption.SecondClientSavedServerData;
}
