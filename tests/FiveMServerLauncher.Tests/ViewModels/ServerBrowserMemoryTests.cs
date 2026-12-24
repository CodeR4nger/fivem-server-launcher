using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using FiveMServerLauncher.Service;
using FiveMServerLauncher.Tests.Configuration;
using FiveMServerLauncher.Tests.Localization;
using FiveMServerLauncher.Tests.Service;
using FiveMServerLauncher.ViewModels;
using Xunit;

namespace FiveMServerLauncher.Tests.ViewModels;

// The browser must not keep what nobody looks at: hidden rows and scrolled-away icons.
public class ServerBrowserMemoryTests
{
    [Fact]
    public async Task SetShown_WhenHiddenForTheWholeLifetime_ShouldReleaseTheRowsAndReloadOnReturn()
    {
        // Given — a loaded browser with a search
        var lifetime = new ManualDelay();
        var browser = CreateBrowser(lifetime);
        browser.SetShown(true);
        await browser.EnsureLoadedAsync();
        browser.SelectedSortOption = browser.SortOptions[2];

        // When
        browser.SetShown(false);
        Assert.Equal(2, browser.Servers.Count);
        await lifetime.ElapseAsync();

        // Then — the rows are gone without reading as "no match" or a failure
        Assert.Empty(browser.Servers);
        Assert.False(browser.IsNoMatch);
        Assert.False(browser.ShowsLoadFailure);

        // And a return loads them again in the chosen order
        browser.SetShown(true);
        await browser.EnsureLoadedAsync();
        Assert.Equal(["Alpha", "Beta"], browser.Servers.Select(s => s.Name));
    }

    [Fact]
    public async Task SetShown_WhenShownAgainInTime_ShouldKeepTheRows()
    {
        // Given
        var lifetime = new ManualDelay();
        var browser = CreateBrowser(lifetime);
        browser.SetShown(true);
        await browser.EnsureLoadedAsync();
        var rows = browser.Servers;

        // When
        browser.SetShown(false);
        browser.SetShown(true);
        await lifetime.ElapseAsync();

        // Then
        Assert.Same(rows, browser.Servers);
    }

    [Fact]
    public void Icon_WhenItsBytesWereCollected_ShouldBeRequestedAgain()
    {
        // Given — a row whose icon nobody else holds any more
        var item = TestCatalog.BrowserItem(new Master.Server
        {
            EndPoint = "y4lg95",
            Data = new Master.ServerData { Hostname = "Alpha" }
        });
        var requests = 0;
        item.SetIconLoader(() =>
        {
            requests++;
            return Task.CompletedTask;
        });
        var bytes = LoadIcon(item);
        Assert.Equal(1, requests);

        // When
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Then — the row did not keep the bytes alive, and asks for them when read again
        Assert.False(bytes.IsAlive);
        Assert.Null(item.Icon);
        Assert.Equal(2, requests);
    }

    [Fact]
    public void Icon_WhenTheServerHasNone_ShouldBeRequestedOnlyOnce()
    {
        // Given — a loader that never delivers
        var item = TestCatalog.BrowserItem(new Master.Server
        {
            EndPoint = "y4lg95",
            Data = new Master.ServerData { Hostname = "Alpha" }
        });
        var requests = 0;
        item.SetIconLoader(() =>
        {
            requests++;
            return Task.CompletedTask;
        });

        // When
        _ = item.Icon;
        _ = item.Icon;

        // Then
        Assert.Equal(1, requests);
    }

    // Not inlined, so no local of the test method keeps the bytes alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadIcon(ServerBrowserItem item)
    {
        var bytes = new byte[1024];
        _ = item.Icon;
        item.SetIcon(bytes);
        Assert.Same(bytes, item.Icon);
        return new WeakReference(bytes);
    }

    private static ServerBrowserViewModel CreateBrowser(ManualDelay lifetime)
    {
        var client = new HttpClient(new FakeHttpMessageHandler(
            HttpStatusCode.OK,
            TestProtobufFrames.Join(
                TestProtobufFrames.BuildFrameStream(Server("aaaaaa", "Beta")),
                TestProtobufFrames.BuildFrameStream(Server("bbbbbb", "Alpha")))));

        return new ServerBrowserViewModel(
            new ServerCatalog(client),
            new FakeServerEnrichmentService(),
            new InMemoryServerRepository(),
            TestLocalizer.English(),
            hiddenRowsDelay: lifetime.WaitAsync);
    }

    private static Master.Server Server(string id, string name) =>
        new() { EndPoint = id, Data = new Master.ServerData { Hostname = name } };

    private sealed class ManualDelay
    {
        private readonly TaskCompletionSource _elapsed = new();
        private Task _wait = Task.CompletedTask;

        public Task WaitAsync(TimeSpan duration, CancellationToken token) =>
            _wait = _elapsed.Task.WaitAsync(token);

        public async Task ElapseAsync()
        {
            _elapsed.TrySetResult();
            await _wait.ContinueWith(_ => { }, TaskScheduler.Default);
            await Task.Delay(50);
        }
    }
}
