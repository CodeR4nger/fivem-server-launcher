namespace FiveMServerLauncher.Service;

/// <summary>
/// One catalog server reduced to what the launcher reads. The catalog keeps ~32k of these
/// for the whole session; the decoded protobuf objects they replace held every published
/// var plus a dictionary per server (~111 MB live instead of a small fraction of it), so a
/// <c>Master.Server</c> must never be stored past the decode of its own frame.
/// </summary>
public sealed class CatalogServer
{
    private CatalogServer(string endPoint, bool hasData, string displayName, CfxServerInfo info)
    {
        EndPoint = endPoint;
        HasData = hasData;
        DisplayName = displayName;
        Info = info;
    }

    /// <summary>The canonical cfx id (in catalog frames <c>EndPoint</c> is the id).</summary>
    public string EndPoint { get; }

    public bool HasData { get; }

    /// <summary>The published project name, or the hostname when that is absent or blank.</summary>
    public string DisplayName { get; }

    public int Players { get; private init; }

    public int MaxPlayers { get; private init; }

    public IReadOnlyList<string> ConnectEndPoints { get; private init; } = [];

    public string? IconUrl { get; private init; }

    public CfxServerInfo Info { get; }

    public static CatalogServer FromProto(Master.Server server)
    {
        var data = server.Data;
        var vars = data?.Vars;
        var projectName = CfxVars.TryGetString(vars, "sv_projectName") ?? data?.Hostname;
        var info = CfxVars.ToServerInfo(
            server.EndPoint,
            projectName,
            vars,
            CfxVars.TryGetString(vars, "requestSteamTicket"));

        if (data is null)
        {
            return new CatalogServer(server.EndPoint, hasData: false, info.ProjectName, info);
        }

        var displayName = string.IsNullOrWhiteSpace(projectName) ? data.Hostname : projectName;

        return new CatalogServer(server.EndPoint, hasData: true, displayName, info)
        {
            Players = data.Clients,
            MaxPlayers = data.SvMaxclients,
            ConnectEndPoints = data.ConnectEndPoints.ToArray(),
            IconUrl = CfxVars.TryGetIconUrl(vars)
        };
    }
}
