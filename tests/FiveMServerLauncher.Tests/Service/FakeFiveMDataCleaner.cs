using FiveMServerLauncher.Domain;
using FiveMServerLauncher.Service;

namespace FiveMServerLauncher.Tests.Service;

internal sealed class FakeFiveMDataCleaner : IFiveMDataCleaner
{
    public const long Gigabyte = 1024L * 1024 * 1024;

    public Dictionary<FiveMDataOption, long>? Sizes { get; set; } = new()
    {
        [FiveMDataOption.ServerCache] = 33 * Gigabyte,
        [FiveMDataOption.FiveMCache] = Gigabyte / 2,
        [FiveMDataOption.BrowserCache] = Gigabyte,
        [FiveMDataOption.Logs] = 1024 * 1024,
        [FiveMDataOption.CrashReports] = 1024 * 1024,
        [FiveMDataOption.BrowserData] = 1024 * 1024,
        [FiveMDataOption.Keybinds] = 1024,
        [FiveMDataOption.FiveMSettings] = 1024,
        [FiveMDataOption.GraphicsSettings] = 1024,
        [FiveMDataOption.SavedServerData] = 1024 * 1024,
        [FiveMDataOption.SecondClientServerCache] = 2 * 1024 * 1024,
        [FiveMDataOption.SecondClientBrowserCache] = 3 * 1024 * 1024,
        [FiveMDataOption.SecondClientBrowserData] = 1024 * 1024,
        [FiveMDataOption.SecondClientSavedServerData] = 1024
    };

    public CleanResult Result { get; set; } = new(IsFiveMRunning: false, 34 * Gigabyte, []);

    public List<FiveMDataBackup> Backups { get; } = [];

    public RestoreResult RestoreResult { get; set; } = new(IsFiveMRunning: false, []);

    public List<FiveMDataBackup> Restored { get; } = [];

    public Exception? Failure { get; set; }

    /// <summary>A backup of every option that needs one, made at a fixed local time.</summary>
    public static FiveMDataBackup FullBackup() => new(
        new FiveMBackup(@"C:\backups\one.zip", new DateTime(2026, 12, 24, 21, 30, 0), ["Kvp"]),
        Enum.GetValues<FiveMDataOption>().Where(option => option.NeedsBackup()).ToArray());

    /// <summary>Holds a clean open so a test can look at the state meanwhile.</summary>
    public Task Gate { get; set; } = Task.CompletedTask;

    /// <summary>Holds each measurement open, in call order.</summary>
    public Queue<Task> MeasureGates { get; } = new();

    public int MeasureCalls { get; private set; }

    public List<IReadOnlyCollection<FiveMDataOption>> Cleared { get; } = [];

    public IProgress<long>? Progress { get; private set; }

    public async Task<IReadOnlyDictionary<FiveMDataOption, long>?> MeasureAsync()
    {
        MeasureCalls++;
        var sizes = Sizes?.ToDictionary();

        if (MeasureGates.TryDequeue(out var gate))
        {
            await gate;
        }

        return Failure is null ? sizes : throw Failure;
    }

    public async Task<CleanResult> ClearAsync(
        IReadOnlyCollection<FiveMDataOption> options,
        IProgress<long>? progress = null)
    {
        Cleared.Add(options);
        Progress = progress;
        await Gate;
        return Failure is null ? Result : throw Failure;
    }

    public Task<IReadOnlyList<FiveMDataBackup>> ListBackupsAsync() =>
        Task.FromResult<IReadOnlyList<FiveMDataBackup>>(Backups.ToArray());

    public async Task<RestoreResult> RestoreAsync(FiveMDataBackup backup)
    {
        Restored.Add(backup);
        await Gate;
        return Failure is null ? RestoreResult : throw Failure;
    }
}
