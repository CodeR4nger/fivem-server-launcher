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
        [FiveMDataOption.SecondClientServerCache] = 2 * 1024 * 1024,
        [FiveMDataOption.SecondClientBrowserCache] = 3 * 1024 * 1024
    };

    public CleanResult Result { get; set; } = new(IsFiveMRunning: false, 34 * Gigabyte, []);

    public Exception? Failure { get; set; }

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
}
