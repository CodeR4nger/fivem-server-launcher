using System.Net;
using System.Net.Http;
using FiveMServerLauncher.Service;
using FiveMServerLauncher.Tests.Launch;
using FiveMServerLauncher.Tests.Service;
using FiveMServerLauncher.ViewModels;
using Xunit;

namespace FiveMServerLauncher.Tests.ViewModels;

// What the user can do while a slow operation of the view model is still running.
public partial class MainViewModelTests
{
    [Fact]
    public void SaveServerDialog_WhileTheRefreshStillRuns_ShouldCloseAtOnceAndReportTheSave()
    {
        // Given — a refresh that has not answered yet
        var refresh = new TaskCompletionSource();
        var vm = CreateViewModelWithPendingRefresh(refresh);
        FillAddDialog(vm, "First", "cfx.re/join/abc123");

        // When
        vm.SaveServerDialogCommand.Execute(null);

        // Then
        Assert.Single(vm.SavedServers);
        Assert.False(vm.IsServerDialogOpen);
        Assert.Equal("Server saved", vm.StatusText);
        refresh.SetResult(); // xUnit waits for the command's async void to finish
    }

    [Fact]
    public async Task SaveServerDialog_WhenItsRefreshEndsLater_ShouldLeaveANewerDialogAlone()
    {
        // Given — a saved server whose refresh is pending, and a second dialog being filled
        var refresh = new TaskCompletionSource();
        var enrichment = new FakeServerEnrichmentService { RefreshDelay = refresh.Task };
        var vm = CreateViewModel(new FakeGameProcessLauncher(), CfxJson("gta5"), enrichment: enrichment);
        FillAddDialog(vm, "First", "cfx.re/join/abc123");
        vm.SaveServerDialogCommand.Execute(null);
        vm.OpenAddServerDialogCommand.Execute(null);
        vm.DialogServerName = "Second";

        // When
        refresh.SetResult();
        await WaitUntilAsync(() => enrichment.RefreshCalls == 1);
        await Task.Delay(50);

        // Then
        Assert.True(vm.IsServerDialogOpen);
        Assert.Equal("Second", vm.DialogServerName);
    }

    [Fact]
    public void SaveServerDialog_WhenPressedAgain_ShouldNotReportTheServerAsADuplicate()
    {
        // Given
        var refresh = new TaskCompletionSource();
        var vm = CreateViewModelWithPendingRefresh(refresh);
        FillAddDialog(vm, "First", "cfx.re/join/abc123");
        vm.SaveServerDialogCommand.Execute(null);

        // When
        vm.SaveServerDialogCommand.Execute(null);

        // Then
        Assert.Single(vm.SavedServers);
        Assert.Equal(string.Empty, vm.DialogError);
        refresh.SetResult();
    }

    [Fact]
    public async Task ConnectFromBrowser_WhileAConnectIsRunning_ShouldBeRefused()
    {
        // Given — a connect waiting for CFX
        var answer = new TaskCompletionSource();
        var launcher = new FakeGameProcessLauncher();
        var vm = CreateViewModel(
            launcher,
            CfxJson("gta5"),
            cfxHttpClient: new HttpClient(new PendingHttpMessageHandler(answer.Task, CfxJson("gta5"))));
        vm.ServerAddress = "cfx.re/join/abc123";
        var running = vm.ConnectAsync();
        var row = TestCatalog.BrowserItem(new Master.Server
        {
            EndPoint = "def456",
            Data = new Master.ServerData { Hostname = "Other" }
        });

        // When
        var canConnect = vm.ConnectBrowserServerCommand.CanExecute(row);
        var refused = vm.ConnectFromBrowserAsync(row);
        answer.SetResult();
        await Task.WhenAll(running, refused);

        // Then — only the running connect launched, and the button said so
        Assert.False(canConnect);
        Assert.Equal("fivem://connect/cfx.re/join/abc123", Assert.Single(launcher.Requests).ToString());
        Assert.True(vm.ConnectBrowserServerCommand.CanExecute(row));
    }

    [Fact]
    public async Task RefreshServerInfo_WhenTheListChangesMeanwhile_ShouldStillRefreshEveryRow()
    {
        // Given — a refresh waiting for the first row's icon
        var icon = new TaskCompletionSource<byte[]?>();
        var vm = CreateViewModel(
            new FakeGameProcessLauncher(),
            CfxJson("gta5"),
            TwoSavedServers(),
            enrichment: new PendingIconEnrichmentService(icon.Task));
        var refresh = vm.RefreshServerInfoAsync();

        // When
        vm.MoveServerToIndex(vm.SavedServers[0], 1);
        icon.SetResult(null);
        await refresh;

        // Then
        Assert.Equal(2, vm.OnlineServerCount);
    }

    [Fact]
    public async Task RefreshServerInfo_ShouldAskOnlyForTheSavedServers()
    {
        // Given
        var enrichment = new FakeServerEnrichmentService();
        var vm = CreateViewModel(
            new FakeGameProcessLauncher(), CfxJson("gta5"), TwoSavedServers(), enrichment: enrichment);

        // When
        await vm.RefreshServerInfoAsync();

        // Then
        Assert.Equal(["abc123", "def456"], enrichment.LastRequestedCfxIds!.Order());
    }

    private static MainViewModel CreateViewModelWithPendingRefresh(TaskCompletionSource refresh) =>
        CreateViewModel(
            new FakeGameProcessLauncher(),
            CfxJson("gta5"),
            enrichment: new FakeServerEnrichmentService { RefreshDelay = refresh.Task });

    private static void FillAddDialog(MainViewModel vm, string name, string address)
    {
        vm.OpenAddServerDialogCommand.Execute(null);
        vm.DialogServerName = name;
        vm.DialogServerAddress = address;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class PendingHttpMessageHandler(Task answer, string json) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await answer;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }

    private sealed class PendingIconEnrichmentService(Task<byte[]?> icon) : IServerEnrichmentService
    {
        private static readonly ServerPresence Online = new(
            true, 5, 10, null, "https://cfx-server-metadata.cfx-services.net/images/a", null, null, null);

        public Task<IReadOnlyDictionary<string, ServerPresence>?> RefreshAsync(
            bool forceRefresh = false,
            IReadOnlySet<string>? cfxIds = null) =>
            Task.FromResult<IReadOnlyDictionary<string, ServerPresence>?>(
                new Dictionary<string, ServerPresence> { ["abc123"] = Online, ["def456"] = Online });

        public Task<byte[]?> GetIconAsync(string iconUrl) => icon;

        public Task<string?> ResolveCfxIdAsync(string address) => Task.FromResult<string?>(null);
    }
}
