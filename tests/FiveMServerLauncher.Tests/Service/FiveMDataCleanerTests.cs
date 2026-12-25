using System.Diagnostics;
using System.IO;
using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Domain;
using FiveMServerLauncher.Service;
using FiveMServerLauncher.Tests.Launch;
using Xunit;

namespace FiveMServerLauncher.Tests.Service;

// Real files in a unique temp directory: what survives on disk is the whole point.
public sealed class FiveMDataCleanerTests : IDisposable
{
    private static readonly FiveMDataOption[] Everything = Enum.GetValues<FiveMDataOption>()
        .Where(option => !option.NeedsBackup())
        .ToArray();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-clean-" + Guid.NewGuid().ToString("N"));
    private readonly string _app;
    private bool _isFiveMRunning;

    public FiveMDataCleanerTests()
    {
        _app = Path.Combine(_root, "FiveM.app");

        Put(@"data\server-cache\db\CURRENT", 1);
        Put(@"data\server-cache-priv\cache_aaa", 100);
        Put(@"data\server-cache-priv\db\000003.log", 10);
        Put(@"data\cache\executable_snapshot.bin", 30);
        Put(@"data\cache\servers\a.ico", 5);
        Put(@"data\nui-storage\Cache\f_1", 7);
        Put(@"data\nui-storage\Default\Code Cache\js\f_2", 8);
        Put(@"data\nui-storage\context-server_42\GPUCache\f_3", 9);
        Put(@"logs\CitizenFX_log.log", 2);
        Put(@"crashes\reports\a.dmp", 3);
        Put(@"data\server-cache-cl2\db\CURRENT", 1);
        Put(@"data\server-cache-priv-cl2\cache_bbb", 4);
        Put(@"data\nui-storage-cl2\Cache\f_4", 5);
        Put(@"data\nui-storage-cl2\context-server_42\Code Cache\f_5", 6);
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Measure_ShouldSizeEachOptionOnItsOwn()
    {
        // When
        var sizes = await Cleaner().MeasureAsync();

        // Then
        Assert.Equal(111, sizes![FiveMDataOption.ServerCache]);
        Assert.Equal(35, sizes[FiveMDataOption.FiveMCache]);
        Assert.Equal(24, sizes[FiveMDataOption.BrowserCache]);
        Assert.Equal(2, sizes[FiveMDataOption.Logs]);
        Assert.Equal(3, sizes[FiveMDataOption.CrashReports]);
        Assert.Equal(5, sizes[FiveMDataOption.SecondClientServerCache]);
        Assert.Equal(11, sizes[FiveMDataOption.SecondClientBrowserCache]);
    }

    [Fact]
    public async Task Measure_WhenAnOptionHasNoFiles_ShouldSizeItZero()
    {
        // Given
        Directory.Delete(Path.Combine(_app, @"data\cache"), recursive: true);

        // When
        var sizes = await Cleaner().MeasureAsync();

        // Then
        Assert.Equal(0, sizes![FiveMDataOption.FiveMCache]);
    }

    [Fact]
    public async Task Measure_WhenFiveMIsNotInstalled_ShouldAnswerNull()
    {
        Assert.Null(await new FiveMDataCleaner(
            new FakeClientInstallLocator { Executables = [] },
            () => false,
            _root,
            new FiveMBackupStore(_root)).MeasureAsync());
    }

    [Fact]
    public async Task Measure_WhenTheFolderDoesNotLookLikeFiveM_ShouldAnswerNull()
    {
        // Given — an install directory without a data folder
        var stranger = Path.Combine(_root, "Somewhere");
        Directory.CreateDirectory(stranger);

        // When / Then
        Assert.Null(await Cleaner(stranger).MeasureAsync());
    }

    [Theory]
    [InlineData(FiveMDataOption.ServerCache, 111, @"data\server-cache", @"data\server-cache-priv")]
    [InlineData(FiveMDataOption.FiveMCache, 35, @"data\cache")]
    [InlineData(
        FiveMDataOption.BrowserCache,
        24,
        @"data\nui-storage\Cache",
        @"data\nui-storage\Default\Code Cache",
        @"data\nui-storage\context-server_42\GPUCache")]
    [InlineData(FiveMDataOption.Logs, 2, "logs")]
    [InlineData(FiveMDataOption.CrashReports, 3, "crashes")]
    [InlineData(
        FiveMDataOption.SecondClientServerCache, 5, @"data\server-cache-cl2", @"data\server-cache-priv-cl2")]
    [InlineData(
        FiveMDataOption.SecondClientBrowserCache,
        11,
        @"data\nui-storage-cl2\Cache",
        @"data\nui-storage-cl2\context-server_42\Code Cache")]
    public async Task Clear_ShouldRemoveOnlyThatOption(FiveMDataOption option, long bytes, params string[] removed)
    {
        // Given — every folder of every option
        var expected = AllFiles().Where(file => !removed.Any(folder => file.StartsWith(folder + @"\"))).ToList();

        // When
        var result = await Cleaner().ClearAsync([option]);

        // Then
        Assert.False(result.IsFiveMRunning);
        Assert.Equal(bytes, result.BytesFreed);
        Assert.Empty(result.Incomplete);
        Assert.Equal(expected, AllFiles());
        Assert.All(removed, folder => Assert.False(Directory.Exists(Path.Combine(_app, folder))));
    }

    [Fact]
    public async Task Clear_WhenEverythingIsChosen_ShouldKeepAllThatIsNotCache()
    {
        // Given — everything that lives beside the caches in a real install
        string[] kept =
        [
            @"CitizenFX.ini",
            @"data\game-storage\game_profiles",
            @"data\game-storage\launcher\Cache\keep.bin",
            @"data\nui-storage-cl2\Default\Network\Cookies",
            @"data\nui-storage\Default\Network\Cookies",
            @"data\nui-storage\Local State",
            @"data\nui-storage\context-server_42\Local Storage\leveldb\CURRENT",
            @"favorites.json",
            @"plugins\mod.asi"
        ];
        foreach (var file in kept)
        {
            Put(file, 3);
        }

        // When
        var result = await Cleaner().ClearAsync(Everything);

        // Then
        Assert.Equal(191, result.BytesFreed);
        Assert.Equal(kept.Order(StringComparer.Ordinal), AllFiles());
    }

    [Fact]
    public async Task Clear_WhileFiveMRuns_ShouldRefuseAndTouchNothing()
    {
        // Given
        var before = AllFiles();
        _isFiveMRunning = true;

        // When
        var result = await Cleaner().ClearAsync(Everything);

        // Then
        Assert.True(result.IsFiveMRunning);
        Assert.Equal(0, result.BytesFreed);
        Assert.Equal(before, AllFiles());
    }

    [Fact]
    public async Task Clear_WhenAFileIsInUse_ShouldLeaveThatFolderWholeAndClearTheRest()
    {
        // Given — a file held open inside the private server cache
        CleanResult result;
        using (File.Open(Path.Combine(_app, @"data\server-cache-priv\cache_aaa"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            // When
            result = await Cleaner().ClearAsync(Everything);
        }

        // Then — never a half-emptied cache
        Assert.Equal([FiveMDataOption.ServerCache], result.Incomplete);
        Assert.Equal(81, result.BytesFreed);
        Assert.Equal([@"data\server-cache-priv\cache_aaa", @"data\server-cache-priv\db\000003.log"], AllFiles());
    }

    [Fact]
    public async Task Clear_WhenAFileIsReadOnly_ShouldStillRemoveIt()
    {
        // Given
        File.SetAttributes(Path.Combine(_app, @"data\cache\servers\a.ico"), FileAttributes.ReadOnly);

        // When
        var result = await Cleaner().ClearAsync([FiveMDataOption.FiveMCache]);

        // Then
        Assert.Empty(result.Incomplete);
        Assert.False(Directory.Exists(Path.Combine(_app, @"data\cache")));
    }

    [Theory]
    [InlineData(@"data\server-cache-priv")]
    [InlineData(@"data\server-cache-priv\moved")]
    public async Task Clear_WhenAFolderIsOrHoldsALink_ShouldLeaveItAndWhatItPointsTo(string link)
    {
        // Given — a cache moved to another place through a junction
        var elsewhere = Path.Combine(_root, "Elsewhere");
        Directory.CreateDirectory(elsewhere);
        var precious = Path.Combine(elsewhere, "precious.bin");
        File.WriteAllBytes(precious, new byte[50]);
        var linkPath = Path.Combine(_app, link);
        if (Directory.Exists(linkPath))
        {
            Directory.Delete(linkPath, recursive: true);
        }

        CreateJunction(linkPath, elsewhere);

        try
        {
            // When
            var sizes = await Cleaner().MeasureAsync();
            var result = await Cleaner().ClearAsync([FiveMDataOption.ServerCache]);

            // Then — not counted, reported, and untouched
            Assert.True(sizes![FiveMDataOption.ServerCache] <= 111);
            Assert.Equal([FiveMDataOption.ServerCache], result.Incomplete);
            Assert.True(File.Exists(precious));
            Assert.True(Directory.Exists(linkPath));
        }
        finally
        {
            Directory.Delete(linkPath); // the link only
        }
    }

    [Fact]
    public async Task Clear_AfterAnInterruptedClean_ShouldCountAndFinishTheLeftovers()
    {
        // Given — a folder an earlier clean had moved aside when the launcher was closed
        Put($@"data\{FiveMDataCleaner.TrashFolderName}\old\cache_zzz", 1000);

        // When
        var sizes = await Cleaner().MeasureAsync();
        var result = await Cleaner().ClearAsync([FiveMDataOption.ServerCache]);

        // Then
        Assert.Equal(1111, sizes![FiveMDataOption.ServerCache]);
        Assert.Equal(1111, result.BytesFreed);
        Assert.False(Directory.Exists(Path.Combine(_app, "data", FiveMDataCleaner.TrashFolderName)));
    }

    [Fact]
    public async Task Clear_ShouldReportTheBytesFreedAsItGoes()
    {
        // Given
        var reported = new List<long>();

        // When
        var result = await Cleaner().ClearAsync(Everything, new SynchronousProgress(reported.Add));

        // Then
        Assert.Equal(reported.Order(), reported);
        Assert.Equal(result.BytesFreed, reported[^1]);
    }

    private FiveMDataCleaner Cleaner(string? installDirectory = null) =>
        new(
            new FakeClientInstallLocator
            {
                Executables = new() { [GameClient.FiveM] = Path.Combine(installDirectory ?? _app, "FiveM.exe") }
            },
            () => _isFiveMRunning,
            Path.Combine(_root, "CitizenFX"),
            new FiveMBackupStore(Path.Combine(_root, "fivem-backups")));

    private void Put(string relativePath, int bytes)
    {
        var path = Path.Combine(_app, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    private List<string> AllFiles() =>
        Directory.EnumerateFiles(_app, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(_app, file))
            .Order(StringComparer.Ordinal)
            .ToList();

    // A junction needs no elevation, unlike a symbolic link.
    private static void CreateJunction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true
        })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    // Progress<T> posts to the thread pool, which would reorder the reports.
    private sealed class SynchronousProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
