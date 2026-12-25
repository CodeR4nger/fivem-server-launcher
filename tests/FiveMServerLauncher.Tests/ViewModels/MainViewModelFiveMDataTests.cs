using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Domain;
using FiveMServerLauncher.Service;
using FiveMServerLauncher.Tests.Launch;
using FiveMServerLauncher.Tests.Localization;
using FiveMServerLauncher.Tests.Service;
using FiveMServerLauncher.ViewModels;
using Xunit;

namespace FiveMServerLauncher.Tests.ViewModels;

// Settings > FiveM data: sizes, selection, the confirmation and the clean itself.
public partial class MainViewModelTests
{
    [Fact]
    public async Task FiveMData_ShouldMeasureOnlyWhenItsTabIsOnScreen()
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner();
        var vm = CreateViewModel(new FakeGameProcessLauncher(), CfxJson("gta5"), dataCleaner: cleaner);

        // When / Then — neither the page nor the tab alone, and again on every visit
        await vm.NavigateAsync(AppPage.Settings);
        Assert.Equal(0, cleaner.MeasureCalls);
        vm.SettingsTab = SettingsTab.FiveMData;
        Assert.Equal(1, cleaner.MeasureCalls);
        await vm.NavigateAsync(AppPage.Servers);
        Assert.Equal(1, cleaner.MeasureCalls);
        await vm.NavigateAsync(AppPage.Settings);
        Assert.Equal(2, cleaner.MeasureCalls);
    }

    [Fact]
    public async Task FiveMData_ShouldShowEachSizeAndPreselectNothing()
    {
        // When
        var vm = await OpenFiveMDataAsync(new FakeFiveMDataCleaner());

        // Then
        Assert.Equal(
            [
                "33.0 GB", "512 MB", "1.0 GB", "1 MB", "1 MB",
                "1 MB", "1 KB", "1 KB", "1 KB", "1 MB",
                "2 MB", "3 MB", "1 MB", "1 KB"
            ],
            vm.FiveMData.Rows.Select(row => row.SizeText));
        Assert.All(vm.FiveMData.Rows, row => Assert.True(row.CanSelect));
        Assert.All(vm.FiveMData.Rows, row => Assert.False(row.IsSelected));
        Assert.False(vm.ClearFiveMDataCommand.CanExecute(null));
        Assert.Equal("Clear selected", vm.FiveMData.ClearText);
    }

    [Fact]
    public async Task FiveMData_WhileMeasuring_ShouldSayCalculating()
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner();
        var measured = new TaskCompletionSource();
        cleaner.MeasureGates.Enqueue(measured.Task);
        var vm = CreateViewModel(new FakeGameProcessLauncher(), CfxJson("gta5"), dataCleaner: cleaner);

        // When
        var measuring = vm.FiveMData.RefreshAsync();

        // Then
        Assert.All(vm.FiveMData.Rows, row => Assert.Equal("Calculating...", row.SizeText));
        Assert.All(vm.FiveMData.Rows, row => Assert.False(row.CanSelect));
        measured.SetResult();
        await measuring;
        Assert.All(vm.FiveMData.Rows, row => Assert.True(row.CanSelect));
    }

    [Fact]
    public async Task FiveMData_WhenAnOlderMeasurementEndsLast_ShouldKeepTheNewerSizes()
    {
        // Given — a slow measurement, then a quick one with other sizes
        var cleaner = new FakeFiveMDataCleaner();
        var slow = new TaskCompletionSource();
        cleaner.MeasureGates.Enqueue(slow.Task);
        var vm = CreateViewModel(new FakeGameProcessLauncher(), CfxJson("gta5"), dataCleaner: cleaner);
        var older = vm.FiveMData.RefreshAsync();
        cleaner.Sizes![FiveMDataOption.ServerCache] = FakeFiveMDataCleaner.Gigabyte;
        await vm.FiveMData.RefreshAsync();

        // When
        slow.SetResult();
        await older;

        // Then
        Assert.Equal("1.0 GB", vm.FiveMData.Rows[0].SizeText);
    }

    [Fact]
    public async Task FiveMData_WhenAnOptionIsEmpty_ShouldNotOfferIt()
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner();
        cleaner.Sizes![FiveMDataOption.FiveMCache] = 0;
        var vm = await OpenFiveMDataAsync(cleaner);

        // When
        vm.FiveMData.ToggleSelectAllCommand.Execute(null);

        // Then
        Assert.Equal("Nothing to clear", vm.FiveMData.Rows[1].SizeText);
        Assert.False(vm.FiveMData.Rows[1].IsSelected);
        Assert.All(vm.FiveMData.Rows.Where(row => row.Option != FiveMDataOption.FiveMCache), row => Assert.True(row.IsSelected));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FiveMData_WhenFiveMIsNotFoundOrCannotBeRead_ShouldOfferNothing(bool fails)
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner
        {
            Sizes = null,
            Failure = fails ? new InvalidOperationException("Simulated") : null
        };

        // When
        var vm = await OpenFiveMDataAsync(cleaner);

        // Then
        Assert.True(vm.FiveMData.IsNotFound);
        Assert.False(vm.FiveMData.ToggleSelectAllCommand.CanExecute(null));
    }

    [Fact]
    public async Task FiveMDataSelectAll_WhenEverythingIsSelected_ShouldClearTheSelection()
    {
        // Given
        var vm = await OpenFiveMDataAsync(new FakeFiveMDataCleaner());
        Assert.Equal("Select all", vm.FiveMData.SelectAllText);

        // When / Then
        vm.FiveMData.ToggleSelectAllCommand.Execute(null);
        Assert.All(vm.FiveMData.Rows, row => Assert.True(row.IsSelected));
        Assert.Equal("Select none", vm.FiveMData.SelectAllText);
        Assert.Equal("Clear selected (34.5 GB)", vm.FiveMData.ClearText);

        vm.FiveMData.ToggleSelectAllCommand.Execute(null);
        Assert.All(vm.FiveMData.Rows, row => Assert.False(row.IsSelected));
    }

    [Fact]
    public async Task FiveMDataGroups_ShouldKeepTheSecondClientApart()
    {
        // When
        var vm = await OpenFiveMDataAsync(new FakeFiveMDataCleaner());

        // Then — every option sits in exactly one group
        Assert.Equal(["FREE UP SPACE", "RESET", "SECOND CLIENT"], vm.FiveMData.Groups.Select(group => group.Title));
        Assert.Equal(vm.FiveMData.Rows, vm.FiveMData.Groups.SelectMany(group => group.Rows));
        Assert.Equal(
            [
                "Server cache (second client)", "In-game browser cache (second client)",
                "In-game browser data (second client)", "Saved server data (second client)"
            ],
            vm.FiveMData.Groups[2].Rows.Select(row => row.Name));
        Assert.Equal(Enum.GetValues<FiveMDataOption>().Order(), vm.FiveMData.Rows.Select(row => row.Option).Order());
        Assert.All(vm.FiveMData.Rows, row => Assert.NotEqual(row.Name, row.Description));
        Assert.All(vm.FiveMData.Groups, group => Assert.True(group.IsShown));
    }

    [Fact]
    public async Task FiveMDataGroups_WithoutSecondClientData_ShouldHideThatGroup()
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner();
        cleaner.Sizes!.Remove(FiveMDataOption.SecondClientServerCache);
        cleaner.Sizes.Remove(FiveMDataOption.SecondClientBrowserCache);
        cleaner.Sizes.Remove(FiveMDataOption.SecondClientBrowserData);
        cleaner.Sizes.Remove(FiveMDataOption.SecondClientSavedServerData);

        // When
        var vm = await OpenFiveMDataAsync(cleaner);

        // Then
        Assert.Equal([true, true, false], vm.FiveMData.Groups.Select(group => group.IsShown));
    }

    [Fact]
    public async Task FiveMDataGroups_WhileMeasuringAgain_ShouldNotFlicker()
    {
        // Given — a shown second client group
        var cleaner = new FakeFiveMDataCleaner();
        var vm = await OpenFiveMDataAsync(cleaner);
        var measured = new TaskCompletionSource();
        cleaner.MeasureGates.Enqueue(measured.Task);

        // When
        var measuring = vm.FiveMData.RefreshAsync();

        // Then
        Assert.True(vm.FiveMData.Groups[2].IsShown);
        measured.SetResult();
        await measuring;
    }

    [Fact]
    public async Task ClearFiveMData_ShouldAskFirstAndNameWhatGoes()
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner();
        var vm = await OpenFiveMDataAsync(cleaner);
        vm.FiveMData.Rows[0].IsSelected = true;

        // When
        vm.ClearFiveMDataCommand.Execute(null);

        // Then
        Assert.True(vm.IsConfirmOpen);
        Assert.Contains("Server cache (33.0 GB)", vm.ConfirmText);
        Assert.DoesNotContain("FiveM cache", vm.ConfirmText);
        vm.CancelConfirmCommand.Execute(null);
        Assert.Empty(cleaner.Cleared);
    }

    [Fact]
    public async Task ClearFiveMData_WhenConfirmed_ShouldClearTheSelectionAndMeasureAgain()
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner();
        var vm = await OpenFiveMDataAsync(cleaner);
        vm.FiveMData.Rows[0].IsSelected = true;
        vm.FiveMData.Rows[2].IsSelected = true;

        // When
        await ConfirmClearAsync(vm);

        // Then
        Assert.Equal([FiveMDataOption.ServerCache, FiveMDataOption.BrowserCache], Assert.Single(cleaner.Cleared));
        Assert.Equal("Freed 34.0 GB", vm.FiveMData.ResultText);
        Assert.Equal(2, cleaner.MeasureCalls);
        Assert.All(vm.FiveMData.Rows, row => Assert.False(row.IsSelected));
    }

    [Fact]
    public async Task ClearFiveMData_WhileItRuns_ShouldBlockConnectsAndShowProgress()
    {
        // Given
        var done = new TaskCompletionSource();
        var cleaner = new FakeFiveMDataCleaner { Gate = done.Task };
        var vm = await OpenFiveMDataAsync(cleaner);
        vm.FiveMData.Rows[0].IsSelected = true;
        vm.ServerAddress = "cfx.re/join/abc123";

        // When
        vm.ClearFiveMDataCommand.Execute(null);
        vm.ConfirmCommand.Execute(null);

        // Then
        Assert.True(vm.IsBusy);
        Assert.False(vm.ConnectCommand.CanExecute(null));
        Assert.False(vm.ClearFiveMDataCommand.CanExecute(null));
        Assert.All(vm.FiveMData.Rows, row => Assert.False(row.CanSelect));
        Assert.Equal("Clearing... 0 B", vm.FiveMData.ResultText);
        cleaner.Progress!.Report(2 * FakeFiveMDataCleaner.Gigabyte);
        await WaitUntilAsync(() => vm.FiveMData.ResultText == "Clearing... 2.0 GB");

        done.SetResult();
        await WaitUntilAsync(() => !vm.IsBusy);
        Assert.True(vm.ConnectCommand.CanExecute(null));
    }

    [Fact]
    public async Task ClearFiveMData_WhenAConnectStartedBehindTheQuestion_ShouldNotClear()
    {
        // Given — the question is up when a tray or web link connect starts
        var answer = new TaskCompletionSource();
        var cleaner = new FakeFiveMDataCleaner();
        var vm = CreateViewModel(
            new FakeGameProcessLauncher(),
            CfxJson("gta5"),
            cfxHttpClient: new HttpClient(new PendingHttpMessageHandler(answer.Task, CfxJson("gta5"))),
            dataCleaner: cleaner);
        await vm.FiveMData.RefreshAsync();
        vm.FiveMData.Rows[0].IsSelected = true;
        vm.ClearFiveMDataCommand.Execute(null);
        var connect = vm.HandleForwardedConnectAsync("cfx.re/join/abc123");

        // When
        vm.ConfirmCommand.Execute(null);
        answer.SetResult();
        await connect;

        // Then
        Assert.Empty(cleaner.Cleared);
    }

    [Theory]
    [InlineData(true, 0, "Close FiveM first")]
    [InlineData(false, 2, "Freed 2.0 GB. Could not clear: Server cache")]
    public async Task ClearFiveMData_WhenNotEverythingWent_ShouldSaySo(bool running, int gigabytes, string expected)
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner
        {
            Result = new CleanResult(
                running, gigabytes * FakeFiveMDataCleaner.Gigabyte, running ? [] : [FiveMDataOption.ServerCache])
        };
        var vm = await OpenFiveMDataAsync(cleaner);
        vm.FiveMData.Rows[0].IsSelected = true;

        // When
        await ConfirmClearAsync(vm);

        // Then
        Assert.Equal(expected, vm.FiveMData.ResultText);
    }

    [Fact]
    public async Task ClearFiveMData_WhenItFailsUnexpectedly_ShouldSaySoOnItsOwnTab()
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner();
        var vm = await OpenFiveMDataAsync(cleaner);
        vm.FiveMData.Rows[0].IsSelected = true;
        cleaner.Failure = new InvalidOperationException("Simulated");

        // When
        await ConfirmClearAsync(vm);

        // Then
        Assert.Equal("Something went wrong", vm.FiveMData.ResultText);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task FiveMData_WhenTheLanguageChanges_ShouldRewriteEveryText()
    {
        // Given
        var localizer = TestLocalizer.English();
        var cleaner = new FakeFiveMDataCleaner();
        var vm = CreateViewModel(
            new FakeGameProcessLauncher(), CfxJson("gta5"), localizer: localizer, dataCleaner: cleaner);
        await vm.FiveMData.RefreshAsync();
        vm.FiveMData.Rows[0].IsSelected = true;

        // When
        localizer.SetLanguage("es");

        // Then
        Assert.Equal("33,0 GB", vm.FiveMData.Rows[0].SizeText);
        Assert.NotEqual("Server cache", vm.FiveMData.Rows[0].Name);
        Assert.NotEqual("Select all", vm.FiveMData.SelectAllText);
        Assert.DoesNotContain("Clear selected", vm.FiveMData.ClearText);
    }

    [Fact]
    public async Task ClearFiveMData_OnlyCaches_ShouldAskWithoutMentioningABackup()
    {
        // Given
        var vm = await OpenFiveMDataAsync(new FakeFiveMDataCleaner());
        Row(vm, FiveMDataOption.ServerCache).IsSelected = true;

        // When
        vm.ClearFiveMDataCommand.Execute(null);

        // Then
        Assert.False(vm.IsConfirmDestructive);
        Assert.DoesNotContain("acked up", vm.ConfirmText);
    }

    [Theory]
    [InlineData(FiveMDataOption.Keybinds)]
    [InlineData(FiveMDataOption.SecondClientSavedServerData)]
    public async Task ClearFiveMData_WithAReset_ShouldWarnAndPromiseTheBackup(FiveMDataOption reset)
    {
        // Given — a reset among caches, in either group
        var vm = await OpenFiveMDataAsync(new FakeFiveMDataCleaner());
        Row(vm, FiveMDataOption.ServerCache).IsSelected = true;
        Row(vm, reset).IsSelected = true;

        // When
        vm.ClearFiveMDataCommand.Execute(null);

        // Then
        Assert.True(vm.IsConfirmDestructive);
        Assert.Contains("Backed up first", vm.ConfirmText);
        Assert.Contains("do not share it", vm.ConfirmText);
    }

    [Fact]
    public async Task FiveMDataRows_ShouldSayWhetherTheyCanBeRestored()
    {
        // When
        var vm = await OpenFiveMDataAsync(new FakeFiveMDataCleaner());

        // Then — the second client's group mixes both kinds
        Assert.All(vm.FiveMData.Rows, row => Assert.Equal(
            row.Option.NeedsBackup() ? "Can be restored" : "Deleted for good",
            row.RestoreNote));
    }

    [Fact]
    public async Task ClearFiveMData_MixingBothKinds_ShouldListThemApart()
    {
        // Given
        var vm = await OpenFiveMDataAsync(new FakeFiveMDataCleaner());
        Row(vm, FiveMDataOption.SecondClientServerCache).IsSelected = true;
        Row(vm, FiveMDataOption.SecondClientSavedServerData).IsSelected = true;

        // When
        vm.ClearFiveMDataCommand.Execute(null);

        // Then
        var lines = vm.ConfirmText.ReplaceLineEndings("\n").Split('\n');
        Assert.Equal("• Server cache (second client) (2 MB)", lines[Array.IndexOf(lines, "Deleted for good:") + 1]);
        Assert.Equal(
            "• Saved server data (second client) (1 KB)",
            lines[Array.IndexOf(lines, "Backed up first, can be restored:") + 1]);
    }

    [Fact]
    public async Task ClearFiveMData_OnlyResets_ShouldNotMentionDeletingForGood()
    {
        // Given
        var vm = await OpenFiveMDataAsync(new FakeFiveMDataCleaner());
        Row(vm, FiveMDataOption.Keybinds).IsSelected = true;

        // When
        vm.ClearFiveMDataCommand.Execute(null);

        // Then
        Assert.DoesNotContain("for good", vm.ConfirmText);
        Assert.Contains("• Keybinds (1 KB)", vm.ConfirmText);
    }

    [Fact]
    public async Task ClearFiveMData_WhenABackupWasMade_ShouldSaySoAndListIt()
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner { Result = new CleanResult(false, 1024, [], IsBackedUp: true) };
        var vm = await OpenFiveMDataAsync(cleaner);
        Assert.False(vm.FiveMData.HasBackups);
        Row(vm, FiveMDataOption.Keybinds).IsSelected = true;
        cleaner.Backups.Add(FakeFiveMDataCleaner.FullBackup());

        // When
        await ConfirmClearAsync(vm);

        // Then
        Assert.Equal("Freed 1 KB. A backup was saved.", vm.FiveMData.ResultText);
        Assert.True(vm.FiveMData.HasBackups);
        var backup = Assert.Single(vm.FiveMData.Backups);
        Assert.Contains("2026", backup.Title);
        Assert.StartsWith("In-game browser data, Keybinds, FiveM settings", backup.Contents);
    }

    [Fact]
    public async Task ClearFiveMData_WhenTheBackupFails_ShouldSayNothingWasChanged()
    {
        // Given
        var cleaner = new FakeFiveMDataCleaner();
        var vm = await OpenFiveMDataAsync(cleaner);
        Row(vm, FiveMDataOption.Keybinds).IsSelected = true;
        cleaner.Failure = new FiveMBackupException("Simulated");

        // When
        await ConfirmClearAsync(vm);

        // Then
        Assert.Contains("nothing was changed", vm.FiveMData.ResultText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FiveMData_WhenTheBackupFolderCannotBeWritten_ShouldPointAtTheFolder(bool restoring)
    {
        // Given
        var (vm, cleaner) = await OpenWithABackupAsync();
        Row(vm, FiveMDataOption.Keybinds).IsSelected = true;
        cleaner.Failure = new FiveMBackupFolderException("Simulated");

        // When
        if (restoring)
        {
            vm.RestoreFiveMDataCommand.Execute(vm.FiveMData.Backups[0]);
        }
        else
        {
            vm.ClearFiveMDataCommand.Execute(null);
        }

        vm.ConfirmCommand.Execute(null);
        await WaitUntilAsync(() => !vm.IsBusy);

        // Then — closing FiveM would not help
        Assert.Contains("free space", vm.FiveMData.ResultText);
        Assert.Contains("Nothing was changed", vm.FiveMData.ResultText);
        Assert.DoesNotContain("RedM", vm.FiveMData.ResultText);
    }

    [Fact]
    public async Task RestoreFiveMData_ShouldAskFirstThenRestoreThatBackup()
    {
        // Given
        var (vm, cleaner) = await OpenWithABackupAsync();
        var row = vm.FiveMData.Backups[0];

        // When / Then — the question names the backup and what it brings back
        vm.RestoreFiveMDataCommand.Execute(row);
        Assert.True(vm.IsConfirmDestructive);
        Assert.Contains(row.Title, vm.ConfirmText);
        Assert.Contains("• Keybinds", vm.ConfirmText);
        Assert.Empty(cleaner.Restored);

        vm.ConfirmCommand.Execute(null);
        await WaitUntilAsync(() => !vm.IsBusy);
        Assert.Equal(row.Backup, Assert.Single(cleaner.Restored));
        Assert.Equal("Backup restored", vm.FiveMData.ResultText);
        Assert.Equal(2, cleaner.MeasureCalls);
    }

    [Fact]
    public async Task RestoreFiveMData_WhileItRuns_ShouldBlockConnectsAndCleans()
    {
        // Given
        var (vm, cleaner) = await OpenWithABackupAsync();
        var done = new TaskCompletionSource();
        cleaner.Gate = done.Task;
        vm.ServerAddress = "cfx.re/join/abc123";

        // When
        vm.RestoreFiveMDataCommand.Execute(vm.FiveMData.Backups[0]);
        vm.ConfirmCommand.Execute(null);

        // Then
        Assert.Equal("Restoring...", vm.FiveMData.ResultText);
        Assert.False(vm.ConnectCommand.CanExecute(null));
        Assert.False(vm.RestoreFiveMDataCommand.CanExecute(vm.FiveMData.Backups[0]));
        Assert.All(vm.FiveMData.Rows, row => Assert.False(row.CanSelect));
        done.SetResult();
        await WaitUntilAsync(() => !vm.IsBusy);
    }

    [Theory]
    [InlineData(true, false, "Close FiveM first")]
    [InlineData(false, false, "Backup restored, except: Keybinds")]
    [InlineData(false, true, "This backup could not be restored. Nothing was changed.")]
    public async Task RestoreFiveMData_WhenNotEverythingCameBack_ShouldSaySo(bool running, bool fails, string expected)
    {
        // Given
        var (vm, cleaner) = await OpenWithABackupAsync();
        cleaner.RestoreResult = new RestoreResult(running, running ? [] : [FiveMDataOption.Keybinds]);
        cleaner.Failure = fails ? new FiveMBackupException("Simulated") : null;

        // When
        vm.RestoreFiveMDataCommand.Execute(vm.FiveMData.Backups[0]);
        vm.ConfirmCommand.Execute(null);
        await WaitUntilAsync(() => !vm.IsBusy);

        // Then
        Assert.Equal(expected, vm.FiveMData.ResultText);
    }

    private static FiveMDataRow Row(MainViewModel vm, FiveMDataOption option) =>
        vm.FiveMData.Rows.Single(row => row.Option == option);

    private static async Task<(MainViewModel, FakeFiveMDataCleaner)> OpenWithABackupAsync()
    {
        var cleaner = new FakeFiveMDataCleaner();
        cleaner.Backups.Add(FakeFiveMDataCleaner.FullBackup());
        return (await OpenFiveMDataAsync(cleaner), cleaner);
    }

    private static async Task<MainViewModel> OpenFiveMDataAsync(FakeFiveMDataCleaner cleaner)
    {
        var vm = CreateViewModel(new FakeGameProcessLauncher(), CfxJson("gta5"), dataCleaner: cleaner);
        await vm.NavigateAsync(AppPage.Settings);
        vm.SettingsTab = SettingsTab.FiveMData;
        return vm;
    }

    private static async Task ConfirmClearAsync(MainViewModel vm)
    {
        vm.ClearFiveMDataCommand.Execute(null);
        vm.ConfirmCommand.Execute(null);
        await WaitUntilAsync(() => !vm.IsBusy);
    }
}
