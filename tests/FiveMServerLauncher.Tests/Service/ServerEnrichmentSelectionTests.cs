using System.Net;
using System.Net.Http;
using FiveMServerLauncher.Service;
using Xunit;

namespace FiveMServerLauncher.Tests.Service;

public class ServerEnrichmentSelectionTests
{
    [Fact]
    public async Task Refresh_WhenGivenCfxIds_ShouldAnswerOnlyThePublishedOnesAmongThem()
    {
        // Given — two published servers, the wanted one listed twice
        var service = Service(Server("abc123", 5), Server("def456", 6), Server("abc123", 7));

        // When
        var presence = await service.RefreshAsync(cfxIds: new HashSet<string> { "abc123", "gone99" });

        // Then — the first listing wins, an unpublished id is simply absent
        var (id, server) = Assert.Single(presence!);
        Assert.Equal("abc123", id);
        Assert.Equal(5, server.Players);
    }

    [Fact]
    public async Task Refresh_WhenGivenNoCfxIds_ShouldAnswerEveryServer()
    {
        // When
        var presence = await Service(Server("abc123", 5), Server("def456", 6)).RefreshAsync();

        // Then
        Assert.Equal(["abc123", "def456"], presence!.Keys.Order());
    }

    private static ServerEnrichmentService Service(params Master.Server[] servers) =>
        new(new HttpClient(new FakeHttpMessageHandler(
            HttpStatusCode.OK,
            TestProtobufFrames.Join(servers.Select(TestProtobufFrames.BuildFrameStream).ToArray()))));

    private static Master.Server Server(string id, int players) =>
        new() { EndPoint = id, Data = new Master.ServerData { Clients = players } };
}
