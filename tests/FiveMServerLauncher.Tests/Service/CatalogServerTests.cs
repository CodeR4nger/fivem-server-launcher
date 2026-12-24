using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Service;
using Xunit;

namespace FiveMServerLauncher.Tests.Service;

public class CatalogServerTests
{
    [Fact]
    public void FromProto_ShouldKeepEveryFieldTheLauncherReads()
    {
        // Given
        var proto = new Master.Server
        {
            EndPoint = "y4lg95",
            Data = new Master.ServerData
            {
                Hostname = "Host name",
                Clients = 12,
                SvMaxclients = 64,
                ConnectEndPoints = { "149.56.120.52:30320", "play.example.com:30120" },
                Vars =
                {
                    ["sv_projectName"] = "Project name",
                    ["gamename"] = "rdr3",
                    ["icon_url"] = "https://cfx-server-metadata.cfx-services.net/images/a",
                    ["sv_enforceGameBuild"] = "3095",
                    ["sv_pureLevel"] = "1",
                    ["sv_enforceSteamAuth"] = "true",
                    ["sv_defaultGameBuild"] = "2699",
                    ["sv_replaceExeToSwitchBuilds"] = "false",
                    ["sv_poolSizesIncrease"] = """{"TxdStore":100}""",
                    ["requestSteamTicket"] = "on"
                }
            }
        };

        // When
        var server = CatalogServer.FromProto(proto);

        // Then
        Assert.Equal("y4lg95", server.EndPoint);
        Assert.True(server.HasData);
        Assert.Equal("Project name", server.DisplayName);
        Assert.Equal(12, server.Players);
        Assert.Equal(64, server.MaxPlayers);
        Assert.Equal(["149.56.120.52:30320", "play.example.com:30120"], server.ConnectEndPoints);
        Assert.Equal("https://cfx-server-metadata.cfx-services.net/images/a", server.IconUrl);
        Assert.Equal("y4lg95", server.Info.CfxId);
        Assert.Equal("Project name", server.Info.ProjectName);
        Assert.Equal(GameClient.RedM, server.Info.GameClient);
        Assert.Equal(3095, server.Info.EnforceGameBuild);
        Assert.Equal(1, server.Info.PureLevel);
        Assert.True(server.Info.SteamEnforced);
        Assert.Equal(2699, server.Info.DefaultGameBuild);
        Assert.False(server.Info.ReplaceExecutableToSwitchBuilds);
        Assert.Equal("""{"TxdStore":100}""", server.Info.PoolSizesIncrease);
        Assert.True(server.Info.RequestSteamTicket);
    }

    [Fact]
    public void FromProto_WhenProjectNameIsAbsent_ShouldNameTheServerByItsHostname()
    {
        // Given
        var proto = new Master.Server { EndPoint = "y4lg95", Data = new Master.ServerData { Hostname = "Host name" } };

        // When
        var server = CatalogServer.FromProto(proto);

        // Then
        Assert.Equal("Host name", server.DisplayName);
        Assert.Equal("Host name", server.Info.ProjectName);
    }

    [Fact]
    public void FromProto_WhenProjectNameIsBlank_ShouldDisplayTheHostnameAndKeepThePublishedProjectName()
    {
        // Given
        var proto = new Master.Server
        {
            EndPoint = "y4lg95",
            Data = new Master.ServerData { Hostname = "Host name", Vars = { ["sv_projectName"] = " " } }
        };

        // When
        var server = CatalogServer.FromProto(proto);

        // Then
        Assert.Equal("Host name", server.DisplayName);
        Assert.Equal(" ", server.Info.ProjectName);
    }

    [Fact]
    public void FromProto_WhenTheServerCarriesNoData_ShouldSayItHasNone()
    {
        // When
        var server = CatalogServer.FromProto(new Master.Server { EndPoint = "y4lg95" });

        // Then
        Assert.Equal("y4lg95", server.EndPoint);
        Assert.False(server.HasData);
        Assert.Empty(server.ConnectEndPoints);
    }
}
