using System;
using System.Collections.Generic;

namespace CodexMonitor.Core.RateLimits;

public sealed record RateLimitWindow(string Slot, int? DurationMinutes, decimal? UsedPercent, DateTimeOffset? ResetsAtUtc)
{
    public decimal? RemainingPercent => UsedPercent is { } used ? Math.Max(0m, 100m - used) : null;
}

public sealed record RateLimitCredits(bool? HasCredits, bool? Unlimited, string? Balance);

public sealed record SpendLimit(string? Unit, string? Used, string? Limit, decimal? RemainingPercent, bool? Reached);

public sealed record RateLimitGroup(
    string? Id, string? Name, IReadOnlyList<RateLimitWindow> Windows,
    RateLimitCredits? Credits, SpendLimit? SpendLimit, string? ReachedType);

public sealed record RateLimitSnapshot(
    string? PlanType, IReadOnlyList<RateLimitGroup> Groups,
    int? AvailableResetCredits, DateTimeOffset RetrievedAtUtc);
