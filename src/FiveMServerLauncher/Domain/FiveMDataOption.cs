namespace FiveMServerLauncher.Domain;

/// <summary>
/// The FiveM Legacy data the user can clear, in display order. Every kind must pass its check
/// on a real install before it is released (.scratch/fivem-cleanup/issues/01-safety-check.md).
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

    /// <summary>The second client's (<c>-cl2</c>) own server cache.</summary>
    SecondClientServerCache,

    /// <summary>The second client's own in-game browser cache.</summary>
    SecondClientBrowserCache
}
