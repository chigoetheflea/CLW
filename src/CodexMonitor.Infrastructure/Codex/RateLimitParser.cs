using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CodexMonitor.Core.RateLimits;

namespace CodexMonitor.Infrastructure.Codex;

internal static class RateLimitParser
{
    public static RateLimitSnapshot Parse(JsonElement result, string? accountPlan, DateTimeOffset retrievedAt)
    {
        var groups = new Dictionary<string, (JsonElement Data, string? Id)>(StringComparer.Ordinal);
        var byId = Property(result, "rateLimitsByLimitId");
        if (byId.ValueKind == JsonValueKind.Object)
        {
            foreach (var group in byId.EnumerateObject())
            {
                if (group.Value.ValueKind == JsonValueKind.Object)
                    groups[group.Name] = (group.Value, group.Name);
            }
        }

        var legacy = Property(result, "rateLimits");
        if (legacy.ValueKind == JsonValueKind.Object)
        {
            var id = Text(legacy, "limitId");
            groups.TryAdd(id ?? (groups.ContainsKey("codex") ? "codex" : ""), (legacy, id));
        }

        if (groups.Count == 0)
            throw new RateLimitException(ConnectionStatus.InvalidResponse, "App Server не вернул группы лимитов.");

        var resetCredits = Property(result, "rateLimitResetCredits");
        return new RateLimitSnapshot(accountPlan ?? Text(groups.GetValueOrDefault("codex").Data, "planType")
            ?? Text(legacy, "planType"),
            Array.AsReadOnly(groups.Values.Select(group => ParseGroup(group.Id, group.Data)).ToArray()),
            Integer(resetCredits, "availableCount", 0), retrievedAt.ToUniversalTime());
    }

    private static RateLimitGroup ParseGroup(string? id, JsonElement group)
    {
        var windows = new List<RateLimitWindow>();
        foreach (var slot in new[] { "primary", "secondary" })
        {
            var window = Property(group, slot);
            if (window.ValueKind == JsonValueKind.Object)
                windows.Add(new RateLimitWindow(slot, Integer(window, "windowDurationMins", 1),
                    Percent(window, "usedPercent"), ResetTime(window)));
        }
        var credits = Property(group, "credits");
        var spend = Property(group, "individualLimit");
        var reached = Boolean(group, "spendControlReached");
        return new RateLimitGroup(id, Text(group, "limitName"), windows.AsReadOnly(),
            credits.ValueKind == JsonValueKind.Object
                ? new RateLimitCredits(Boolean(credits, "hasCredits"), Boolean(credits, "unlimited"), Text(credits, "balance"))
                : null,
            spend.ValueKind == JsonValueKind.Object || reached.HasValue
                ? new SpendLimit(Text(spend, "unit"), Text(spend, "used"), Text(spend, "limit"),
                    Percent(spend, "remainingPercent", 100), reached)
                : null,
            Text(group, "rateLimitReachedType"));
    }

    private static int? Integer(JsonElement parent, string name, int min)
    {
        var value = Property(parent, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= min
            ? number : null;
    }

    private static decimal? Percent(JsonElement parent, string name, decimal max = decimal.MaxValue)
    {
        var value = Property(parent, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) && number >= 0 && number <= max
            ? number : null;
    }

    private static DateTimeOffset? ResetTime(JsonElement window)
    {
        var value = Property(window, "resetsAt");
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var seconds))
            return null;
        if (seconds < DateTimeOffset.MinValue.ToUnixTimeSeconds() || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            return null;
        return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }

    private static bool? Boolean(JsonElement parent, string name) => Property(parent, name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };

    internal static string? Text(JsonElement parent, string name) =>
        Property(parent, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    internal static JsonElement Property(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;
}
