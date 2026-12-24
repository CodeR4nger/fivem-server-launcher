using FiveMServerLauncher.Service;

namespace FiveMServerLauncher.Tests.Service;

internal sealed class FakeServerEnrichmentService : IServerEnrichmentService
{
    public IReadOnlyDictionary<string, ServerPresence>? Presence { get; set; }

    public byte[]? Icon { get; set; }

    public string? ResolvedCfxId { get; set; }

    public int RefreshCalls { get; private set; }

    public int ForcedRefreshCalls { get; private set; }

    public int DirectIconCalls { get; private set; }

    public string? LastRequestedIconUrl { get; private set; }

    public IReadOnlySet<string>? LastRequestedCfxIds { get; private set; }

    public int ResolveCalls { get; private set; }

    public bool ThrowOnResolve { get; set; }

    public int ThrowOnRefreshCount { get; set; }

    public Task? RefreshDelay { get; set; }

    public Task<IReadOnlyDictionary<string, ServerPresence>?> RefreshAsync(
        bool forceRefresh = false,
        IReadOnlySet<string>? cfxIds = null)
    {
        LastRequestedCfxIds = cfxIds;
        return RefreshCoreAsync(forceRefresh);
    }

    private async Task<IReadOnlyDictionary<string, ServerPresence>?> RefreshCoreAsync(bool forceRefresh)
    {
        if (RefreshDelay is not null)
        {
            await RefreshDelay;
        }

        RefreshCalls++;
        if (forceRefresh)
        {
            ForcedRefreshCalls++;
        }

        if (ThrowOnRefreshCount > 0)
        {
            ThrowOnRefreshCount--;
            throw new InvalidOperationException("catalog corrupt");
        }

        return Presence;
    }

    public Task<byte[]?> GetIconAsync(string iconUrl)
    {
        DirectIconCalls++;
        LastRequestedIconUrl = iconUrl;
        return Task.FromResult(Icon);
    }

    public Task<string?> ResolveCfxIdAsync(string address)
    {
        ResolveCalls++;

        if (ThrowOnResolve)
        {
            throw new IOException("Simulated capture fault");
        }

        return Task.FromResult(ResolvedCfxId);
    }
}