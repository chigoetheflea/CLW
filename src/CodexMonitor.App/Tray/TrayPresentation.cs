using System;
using System.Globalization;
using System.Linq;
using CodexMonitor.Core.RateLimits;

namespace CodexMonitor.App.Tray;

internal enum TrayLimit { Short, Weekly }
internal enum TrayColor { Unavailable, Red, Orange, Yellow, Green }

internal sealed record TrayBadge(TrayLimit Limit, string Number, TrayColor Color, bool Stale, string Tooltip);

internal static class TrayPresentation
{
    internal const int MaximumTooltipLength = 127;
    private const int WeekMinutes = 7 * 24 * 60;
    private const int GreenThreshold = 50;
    private const int YellowThreshold = 25;
    private const int OrangeThreshold = 10;

    public static TrayBadge Create(TrayLimit limit, RateLimitState state, TimeZoneInfo timeZone)
    {
        var limits = state.Snapshot?.Groups;
        var group = limits?.FirstOrDefault(candidate => candidate.Id == "codex")
            ?? limits?.FirstOrDefault(candidate => candidate.Id is null);
        var window = limit == TrayLimit.Weekly
            ? group?.Windows.FirstOrDefault(candidate => candidate.DurationMinutes == WeekMinutes)
            : group?.Windows.Where(candidate => candidate.DurationMinutes is > 0 and < WeekMinutes)
                .MinBy(candidate => candidate.DurationMinutes);
        var remaining = window?.RemainingPercent;
        var stale = state.Freshness == DataFreshness.Stale;
        var name = limit == TrayLimit.Short ? "Краткосрочный" : "Недельный";
        var tooltip = $"Codex · {name}\nОсталось {Percent(remaining)} · Расход {Percent(window?.UsedPercent)}"
            + $"\nСброс {Local(window?.ResetsAtUtc, timeZone)}\nЗамер {Local(state.Snapshot?.RetrievedAtUtc, timeZone)}"
            + (stale ? "\nДанные устарели" : "");

        return new TrayBadge(limit, IconNumber(remaining), Color(remaining), stale, tooltip);
    }

    internal static TrayColor Color(decimal? remaining) => remaining switch
    {
        null or < 0 or > 100 => TrayColor.Unavailable,
        >= GreenThreshold => TrayColor.Green,
        >= YellowThreshold => TrayColor.Yellow,
        >= OrangeThreshold => TrayColor.Orange,
        _ => TrayColor.Red
    };

    internal static string IconNumber(decimal? remaining) =>
        remaining is >= 0 and <= 100 ? decimal.Floor(remaining.Value).ToString(CultureInfo.InvariantCulture) : "–";

    private static string Percent(decimal? value) => value switch
    {
        > 9999 => ">9999%",
        >= 0 => value.Value.ToString("0.##", CultureInfo.InvariantCulture) + "%",
        _ => "–"
    };

    private static string Local(DateTimeOffset? utc, TimeZoneInfo timeZone) => utc is { } time
        ? TimeZoneInfo.ConvertTime(time, timeZone).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : "–";
}
