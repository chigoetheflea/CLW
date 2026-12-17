using System;
using System.Threading;
using System.Threading.Tasks;

namespace CodexMonitor.Core.RateLimits;

public enum ConnectionStatus
{
    Disconnected, Loading, Ready, Unauthorized, CodexNotFound, ConnectionError, TimedOut, InvalidResponse
}

public enum DataFreshness
{
    Unavailable, Fresh, Stale
}

public sealed record RateLimitState(
    ConnectionStatus Status = ConnectionStatus.Disconnected,
    RateLimitSnapshot? Snapshot = null,
    DataFreshness Freshness = DataFreshness.Unavailable,
    string? Error = null);

public interface IRateLimitSource
{
    Task<RateLimitSnapshot> ReadAsync(CancellationToken cancellationToken);
}

public sealed class RateLimitException(ConnectionStatus status, string message) : Exception(message)
{
    public ConnectionStatus Status { get; } = status;
}

public sealed class RateLimitRefresh(IRateLimitSource source)
{
    private RateLimitState state = new();
    private int refreshing;

    public RateLimitState State => Volatile.Read(ref state);

    public async Task<RateLimitState> RefreshAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref refreshing, 1, 0) != 0)
            return State;

        var previous = State;
        try
        {
            Volatile.Write(ref state, previous with { Status = ConnectionStatus.Loading, Error = null });
            var snapshot = await source.ReadAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Volatile.Write(ref state, new RateLimitState(ConnectionStatus.Ready, snapshot, DataFreshness.Fresh));
            return State;
        }
        catch (RateLimitException error)
        {
            Volatile.Write(ref state, new RateLimitState(error.Status, previous.Snapshot,
                previous.Snapshot is null ? DataFreshness.Unavailable : DataFreshness.Stale, error.Message));
            return State;
        }
        catch
        {
            Volatile.Write(ref state, previous);
            throw;
        }
        finally
        {
            Volatile.Write(ref refreshing, 0);
        }
    }
}
