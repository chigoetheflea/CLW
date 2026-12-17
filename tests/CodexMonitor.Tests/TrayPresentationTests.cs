using CodexMonitor.App.Tray;
using CodexMonitor.Core.RateLimits;
using Xunit;

namespace CodexMonitor.Tests;

public sealed class TrayPresentationTests
{
    private static readonly DateTimeOffset Retrieved = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Reset = Retrieved.AddHours(5);
    private static readonly TimeZoneInfo Local = TimeZoneInfo.CreateCustomTimeZone("Fixed +3",
        TimeSpan.FromHours(3), "Fixed +3", "Fixed +3");

    [Theory]
    [InlineData(-1, nameof(TrayColor.Unavailable))]
    [InlineData(0, nameof(TrayColor.Red))]
    [InlineData(9, nameof(TrayColor.Red))]
    [InlineData(10, nameof(TrayColor.Orange))]
    [InlineData(24, nameof(TrayColor.Orange))]
    [InlineData(25, nameof(TrayColor.Yellow))]
    [InlineData(49, nameof(TrayColor.Yellow))]
    [InlineData(50, nameof(TrayColor.Green))]
    [InlineData(100, nameof(TrayColor.Green))]
    [InlineData(101, nameof(TrayColor.Unavailable))]
    public void ColorThresholdsAreInclusive(int remaining, string color) =>
        Assert.Equal(color, TrayPresentation.Color(remaining).ToString());

    [Fact]
    public void PercentagesAreFormattedWithoutOverstatingTheRemainingAmount()
    {
        Assert.Equal("100", TrayPresentation.IconNumber(100));
        Assert.Equal("0", TrayPresentation.IconNumber(0));
        Assert.Equal("49", TrayPresentation.IconNumber(49.99m));
        Assert.Equal(TrayColor.Yellow, TrayPresentation.Color(49.99m));
        Assert.Equal("–", TrayPresentation.IconNumber(null));
        Assert.Equal("–", TrayPresentation.IconNumber(101));
    }

    [Fact]
    public void TooltipUsesLocalTimeAndRetainsStaleValues()
    {
        var state = State(DataFreshness.Stale, new RateLimitWindow("primary", 300, 75.25m, Reset));
        var badge = TrayPresentation.Create(TrayLimit.Short, state, Local);

        Assert.True(badge.Stale);
        Assert.Equal("24", badge.Number);
        Assert.Equal(TrayColor.Orange, badge.Color);
        Assert.Contains("Краткосрочный", badge.Tooltip);
        Assert.Contains("Осталось 24.75% · Расход 75.25%", badge.Tooltip);
        Assert.Contains("Сброс 01.12.2026 18:00", badge.Tooltip);
        Assert.Contains("Замер 01.12.2026 13:00", badge.Tooltip);
        Assert.EndsWith("Данные устарели", badge.Tooltip);
        Assert.True(badge.Tooltip.Length <= TrayPresentation.MaximumTooltipLength);
    }

    [Fact]
    public void MissingWeeklyWindowDoesNotUseAnotherGroupsWindow()
    {
        var state = State(DataFreshness.Fresh, new RateLimitWindow("secondary", 300, 0m, Reset));
        var badge = TrayPresentation.Create(TrayLimit.Weekly, state, Local);

        Assert.False(badge.Stale);
        Assert.Equal("–", badge.Number);
        Assert.Equal(TrayColor.Unavailable, badge.Color);
        Assert.Contains("Недельный", badge.Tooltip);
        Assert.Contains("Осталось – · Расход –", badge.Tooltip);
        Assert.Contains("Сброс –", badge.Tooltip);
        Assert.Contains("Замер 01.12.2026 13:00", badge.Tooltip);
    }

    [Fact]
    public void PicksWindowsByDurationAndKeepsBothEndpoints()
    {
        var state = State(DataFreshness.Fresh,
            new RateLimitWindow("primary", 10080, 100m, Reset),
            new RateLimitWindow("secondary", 300, 0m, Reset));

        Assert.Equal("100", TrayPresentation.Create(TrayLimit.Short, state, Local).Number);
        Assert.Equal("0", TrayPresentation.Create(TrayLimit.Weekly, state, Local).Number);
    }

    [Theory]
    [InlineData(ConnectionStatus.Disconnected)]
    [InlineData(ConnectionStatus.Loading)]
    [InlineData(ConnectionStatus.CodexNotFound)]
    [InlineData(ConnectionStatus.ConnectionError)]
    [InlineData(ConnectionStatus.Unauthorized)]
    [InlineData(ConnectionStatus.TimedOut)]
    public void NoSnapshotStaysUnavailable(ConnectionStatus status)
    {
        var badge = TrayPresentation.Create(TrayLimit.Short, new RateLimitState(status), Local);
        Assert.Equal("–", badge.Number);
        Assert.Equal(TrayColor.Unavailable, badge.Color);
        Assert.Contains("Замер –", badge.Tooltip);
        Assert.False(badge.Stale);
    }

    [Fact]
    public void TooltipRetainsStaleMarkerEvenWithLongUsageValue()
    {
        var state = State(DataFreshness.Stale, new RateLimitWindow("primary", 300, decimal.MaxValue, Reset));
        var badge = TrayPresentation.Create(TrayLimit.Short, state, Local);
        Assert.Contains(">9999%", badge.Tooltip);
        Assert.EndsWith("Данные устарели", badge.Tooltip);
        Assert.True(badge.Tooltip.Length <= TrayPresentation.MaximumTooltipLength);
    }

    private static RateLimitState State(DataFreshness freshness, params RateLimitWindow[] windows)
    {
        var groups = new RateLimitGroup[]
        {
            new("extra", "Additional", [new("primary", 10080, 0, Reset)], null, null, null),
            new("codex", null, windows, null, null, null)
        };
        return new RateLimitState(ConnectionStatus.Ready, new RateLimitSnapshot("plus", groups, null, Retrieved), freshness);
    }
}
