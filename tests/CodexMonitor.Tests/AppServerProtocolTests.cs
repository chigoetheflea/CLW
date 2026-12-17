using CodexMonitor.Core.RateLimits;
using CodexMonitor.Infrastructure.Codex;
using Xunit;

namespace CodexMonitor.Tests;

public sealed class AppServerProtocolTests
{
    private const string Initialized = """{"id":1,"result":{}}""";
    private const string SignedIn = """{"id":2,"result":{"account":{"type":"chatgpt","planType":"plus"}}}""";
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReadsMultipleGroupsByIdAndMatchesRpcReplies()
    {
        using var messages = new StringReader(string.Join('\n', Initialized,
            """{"method":"account/rateLimits/updated","params":{}}""",
            """{"id":30,"result":{}}""", SignedIn,
            """{"id":"server-1","method":"unhandled/request"}""",
            """
            {"id":3,"result":{"rateLimits":{"limitId":"codex","primary":{"usedPercent":99}},
            "rateLimitsByLimitId":{
            "additional":{"limitName":"Extra","secondary":{"windowDurationMins":50,"usedPercent":0},"unknown":{}},
            "codex":{"secondary":{"windowDurationMins":300,"usedPercent":23.125,"resetsAt":1797467823},
            "primary":{"windowDurationMins":10080,"usedPercent":4}}},
            "rateLimitResetCredits":{"availableCount":1},"unused":true}}
            """.ReplaceLineEndings("")));
        using var written = new StringWriter();
        var protocol = new AppServerProtocol(messages, written, TimeSpan.FromSeconds(1), new FixedClock());

        var snapshot = await protocol.ReadAsync(CancellationToken.None);

        Assert.Equal("plus", snapshot.PlanType);
        Assert.Equal(Now, snapshot.RetrievedAtUtc);
        Assert.Equal(1, snapshot.AvailableResetCredits);
        Assert.Equal(2, snapshot.Groups.Count);
        var main = Assert.Single(snapshot.Groups, group => group.Id == "codex");
        var shortWindow = Assert.Single(main.Windows, window => window.DurationMinutes == 300);
        Assert.Equal(23.125m, shortWindow.UsedPercent);
        Assert.Equal(76.875m, shortWindow.RemainingPercent);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 0, 37, 3, TimeSpan.Zero), shortWindow.ResetsAtUtc);
        Assert.Equal(100m, Assert.Single(snapshot.Groups.Single(group => group.Id == "additional").Windows).RemainingPercent);
        Assert.Contains("\"refreshToken\":false", written.ToString());
        Assert.Contains("\"method\":\"initialized\"", written.ToString());
        Assert.Contains("\"id\":\"server-1\"", written.ToString());
        Assert.Contains("\"method\":\"account/rateLimits/read\"", written.ToString());
    }

    [Fact]
    public async Task MissingWindowAndInvalidValuesStayUnavailable()
    {
        using var messages = new StringReader(string.Join('\n', Initialized, SignedIn,
            """{"id":3,"result":{"rateLimits":{"secondary":null,"primary":{"usedPercent":-1,"windowDurationMins":1.5,"resetsAt":9223372036854775807}}}}"""));
        using var written = new StringWriter();
        var protocol = new AppServerProtocol(messages, written, TimeSpan.FromSeconds(1), new FixedClock());

        var snapshot = await protocol.ReadAsync(CancellationToken.None);

        var window = Assert.Single(Assert.Single(snapshot.Groups).Windows);
        Assert.Null(window.UsedPercent);
        Assert.Null(window.RemainingPercent);
        Assert.Null(window.ResetsAtUtc);
        Assert.Null(window.DurationMinutes);
    }

    [Theory]
    [InlineData("invalid JSON", ConnectionStatus.InvalidResponse)]
    [InlineData("""{"id":2,"result":{"account":null}}""", ConnectionStatus.Unauthorized)]
    [InlineData("""{"id":2,"error":{"code":-32600,"message":"HTTP 401 private-details"}}""", ConnectionStatus.Unauthorized)]
    [InlineData("""{"method":"account/chatgptAuthTokens/refresh","id":9}""", ConnectionStatus.Unauthorized)]
    [InlineData("""{"id":2,"error":{"code":-32601,"message":"private-details"}}""", ConnectionStatus.InvalidResponse)]
    [InlineData("""{"id":2,"error":{"code":-32600,"message":"could not connect private-details"}}""", ConnectionStatus.ConnectionError)]
    public async Task ClassifiesAndSanitizesProtocolFailures(string reply, ConnectionStatus expected)
    {
        using var messages = new StringReader(string.Join('\n', Initialized, reply));
        using var written = new StringWriter();
        var protocol = new AppServerProtocol(messages, written, TimeSpan.FromSeconds(1), new FixedClock());

        var error = await Assert.ThrowsAsync<RateLimitException>(() => protocol.ReadAsync(CancellationToken.None));
        Assert.Equal(expected, error.Status);
        Assert.DoesNotContain("private-details", error.Message);
        Assert.DoesNotContain("account/rateLimits/read", written.ToString());
    }

    [Fact]
    public async Task TimesOutWhenTheServerDoesNotRespond()
    {
        using var reader = new WaitingReader();
        using var writer = new StringWriter();
        var protocol = new AppServerProtocol(reader, writer, TimeSpan.FromMilliseconds(30), new FixedClock());
        var error = await Assert.ThrowsAsync<RateLimitException>(() => protocol.ReadAsync(CancellationToken.None));
        Assert.Equal(ConnectionStatus.TimedOut, error.Status);
    }

    [Fact]
    public async Task CancellationInterruptsAnActiveRead()
    {
        using var reader = new WaitingReader();
        using var writer = new StringWriter();
        using var cancellation = new CancellationTokenSource();
        var protocol = new AppServerProtocol(reader, writer, TimeSpan.FromSeconds(5), new FixedClock());
        var pending = protocol.ReadAsync(cancellation.Token);
        Assert.False(pending.IsCompleted);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task MissingConfiguredExecutableReturnsCodexNotFound()
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"{Guid.NewGuid():N}.exe");
        var error = await Assert.ThrowsAsync<RateLimitException>(() => new CodexAppServerSource(path).ReadAsync(CancellationToken.None));
        Assert.Equal(ConnectionStatus.CodexNotFound, error.Status);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class WaitingReader : TextReader
    {
        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
    }
}
