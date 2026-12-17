using CodexMonitor.Core.RateLimits;
using Xunit;

namespace CodexMonitor.Tests;

public sealed class RateLimitRefreshTests
{
    private static readonly RateLimitSnapshot First = new("plus", [], null, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task KeepsLastSuccessOnFailureAndReplacesItOnRetry()
    {
        var second = First with { RetrievedAtUtc = First.RetrievedAtUtc.AddMinutes(1) };
        var attempts = 0;
        var refresh = new RateLimitRefresh(new Source(_ => ++attempts switch
        {
            1 => Task.FromResult(First),
            2 => Task.FromException<RateLimitSnapshot>(new RateLimitException(ConnectionStatus.ConnectionError, "Ошибка")),
            _ => Task.FromResult(second)
        }));

        Assert.Same(First, (await refresh.RefreshAsync()).Snapshot);
        var stale = await refresh.RefreshAsync();
        Assert.Same(First, stale.Snapshot);
        Assert.Equal(DataFreshness.Stale, stale.Freshness);
        Assert.Equal(ConnectionStatus.ConnectionError, stale.Status);
        Assert.Equal("Ошибка", stale.Error);

        var fresh = await refresh.RefreshAsync();
        Assert.Same(second, fresh.Snapshot);
        Assert.Equal(DataFreshness.Fresh, fresh.Freshness);
        Assert.Null(fresh.Error);
    }

    [Fact]
    public async Task OverlappingRefreshDoesNotStartAnotherRequest()
    {
        var completion = new TaskCompletionSource<RateLimitSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var refresh = new RateLimitRefresh(new Source(_ => { calls++; return completion.Task; }));
        var first = refresh.RefreshAsync();

        var duplicate = await refresh.RefreshAsync();

        Assert.Equal(ConnectionStatus.Loading, duplicate.Status);
        Assert.Equal(1, calls);
        completion.SetResult(First);
        Assert.Same(First, (await first).Snapshot);
    }

    [Fact]
    public async Task CancellationLeavesPriorSnapshotAndAllowsAnotherRequest()
    {
        var attempts = 0;
        var completion = new TaskCompletionSource<RateLimitSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = new RateLimitRefresh(new Source(token =>
            ++attempts == 2 ? completion.Task.WaitAsync(token) : Task.FromResult(First)));
        var original = await refresh.RefreshAsync();
        using var cancellation = new CancellationTokenSource();
        var pending = refresh.RefreshAsync(cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Same(original, refresh.State);
        Assert.Equal(ConnectionStatus.Ready, (await refresh.RefreshAsync()).Status);
        Assert.Equal(3, attempts);
    }

    private sealed class Source(Func<CancellationToken, Task<RateLimitSnapshot>> read) : IRateLimitSource
    {
        public Task<RateLimitSnapshot> ReadAsync(CancellationToken cancellationToken) => read(cancellationToken);
    }
}
