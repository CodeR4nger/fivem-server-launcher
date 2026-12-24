using FiveMServerLauncher.Service;
using Xunit;

namespace FiveMServerLauncher.Tests.Service;

public class MemoryTrimmerTests
{
    [Fact]
    public async Task RequestTrim_WhenAskedSeveralTimesInARow_ShouldTrimOnceAfterTheDelay()
    {
        // Given
        var delay = new TaskCompletionSource();
        var trims = 0;
        var trimmer = new MemoryTrimmer(() => trims++, _ => delay.Task);

        // When
        var pending = trimmer.RequestTrim();
        var coalesced = trimmer.RequestTrim();

        // Then — nothing happens before the delay, one trim after it
        Assert.Equal(0, trims);
        delay.SetResult();
        await Task.WhenAll(pending, coalesced);
        Assert.Equal(1, trims);
    }

    [Fact]
    public async Task RequestTrim_AfterAnEarlierTrim_ShouldTrimAgain()
    {
        // Given
        var trims = 0;
        var trimmer = new MemoryTrimmer(() => trims++, _ => Task.CompletedTask);

        // When
        await trimmer.RequestTrim();
        await trimmer.RequestTrim();

        // Then
        Assert.Equal(2, trims);
    }
}
