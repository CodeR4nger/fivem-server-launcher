using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using FiveMServerLauncher.Service;
using Xunit;

namespace FiveMServerLauncher.Tests.Service;

public class ServerCatalogDownloadTests
{
    private static byte[] OneServer() =>
        TestProtobufFrames.BuildFrameStream(new Master.Server { EndPoint = "y4lg95" });

    [Fact]
    public async Task CreateHttpClient_ShouldAskForACompressedBodyAndDecompressIt()
    {
        // Given — a real loopback server that answers one request with a gzip body
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var request = AnswerOnceWithGzipAsync(listener, "catalog");

        // When
        using var client = ServerCatalog.CreateHttpClient();
        var body = await client.GetStringAsync($"http://127.0.0.1:{port}/");

        // Then
        Assert.Contains("gzip", await request, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("catalog", body);
    }

    [Fact]
    public async Task GetSnapshot_WhenTheFirstDownloadFailsInTransit_ShouldTryOnceMore()
    {
        // Given
        var handler = new SequenceHandler(
            () => throw new HttpRequestException("Simulated reset"),
            () => Ok(new ByteArrayContent(OneServer())));

        // When
        var snapshot = await new ServerCatalog(new HttpClient(handler)).GetSnapshotAsync();

        // Then
        Assert.Equal("y4lg95", Assert.Single(snapshot!).EndPoint);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task GetSnapshot_WhenTheFirstDownloadStalls_ShouldTryOnceMoreAfterTheClientTimeout()
    {
        // Given
        var handler = new SequenceHandler(
            () => Ok(new StreamContent(new StalledStream())),
            () => Ok(new ByteArrayContent(OneServer())));
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(300) };

        // When
        var snapshot = await new ServerCatalog(client).GetSnapshotAsync();

        // Then
        Assert.Single(snapshot!);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task GetSnapshot_WhenBothDownloadsFail_ShouldDegradeToOutageWithoutAThirdTry()
    {
        // Given
        var handler = new SequenceHandler(
            () => throw new HttpRequestException("Simulated reset"),
            () => throw new HttpRequestException("Simulated reset"));

        // When
        var snapshot = await new ServerCatalog(new HttpClient(handler)).GetSnapshotAsync();

        // Then
        Assert.Null(snapshot);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task GetSnapshot_WhenTheServerRefuses_ShouldNotTryAgain()
    {
        // Given — an answer, not a transport failure
        var handler = new SequenceHandler(() => new HttpResponseMessage(HttpStatusCode.TooManyRequests));

        // When
        var snapshot = await new ServerCatalog(new HttpClient(handler)).GetSnapshotAsync();

        // Then
        Assert.Null(snapshot);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task GetSnapshot_WhenTheCompressedBodyIsCorrupt_ShouldDegradeToOutage()
    {
        // Given — what the decompressing stream throws on a damaged gzip body
        var handler = new SequenceHandler(
            () => Ok(new StreamContent(new CorruptGzipStream())),
            () => Ok(new StreamContent(new CorruptGzipStream())));

        // When
        var snapshot = await new ServerCatalog(new HttpClient(handler)).GetSnapshotAsync();

        // Then
        Assert.Null(snapshot);
    }

    [Fact]
    public async Task GetSnapshot_ShouldReportEachDownloadButNotACachedAnswerOrAnOutage()
    {
        // Given — one good download, then an outage
        var handler = new SequenceHandler(
            () => Ok(new ByteArrayContent(OneServer())),
            () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var downloads = 0;
        var catalog = new ServerCatalog(new HttpClient(handler), downloaded: () => downloads++);

        // When
        await catalog.GetSnapshotAsync();
        await catalog.GetSnapshotAsync();
        await catalog.GetSnapshotAsync(forceRefresh: true);

        // Then
        Assert.Equal(2, handler.RequestCount);
        Assert.Equal(1, downloads);
    }

    private static HttpResponseMessage Ok(HttpContent content) =>
        new(HttpStatusCode.OK) { Content = content };

    private static async Task<string> AnswerOnceWithGzipAsync(TcpListener listener, string text)
    {
        using var connection = await listener.AcceptTcpClientAsync();
        await using var stream = connection.GetStream();
        var request = new StringBuilder();
        var buffer = new byte[4096];

        while (!request.ToString().Contains("\r\n\r\n"))
        {
            var read = await stream.ReadAsync(buffer);

            if (read == 0)
            {
                break;
            }

            request.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }

        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(Encoding.ASCII.GetBytes(text));
        }

        var head = $"HTTP/1.1 200 OK\r\nContent-Encoding: gzip\r\nContent-Length: {compressed.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(compressed.ToArray());

        return request.ToString();
    }

    private sealed class SequenceHandler(params Func<HttpResponseMessage>[] answers) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(answers[RequestCount++]());
        }
    }

    private sealed class CorruptGzipStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new InvalidDataException("Simulated corrupt gzip body");
    }
}
