namespace FiveMServerLauncher.Domain;

/// <summary>
/// The FiveM Legacy data the user can clear, in display order. Only kinds checked on a real
/// install belong here (see .scratch/fivem-cleanup/issues/01-safety-check.md).
/// </summary>
public enum FiveMDataOption
{
    /// <summary>Files downloaded from servers; downloaded again on the next join.</summary>
    ServerCache,

    /// <summary>FiveM's own cache; rebuilt on the next start.</summary>
    FiveMCache,

    /// <summary>The in-game browser's cache; cookies and saved page data are not part of it.</summary>
    BrowserCache
}
