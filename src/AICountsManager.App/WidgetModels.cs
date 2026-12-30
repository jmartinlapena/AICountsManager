using System.Text.Json;

namespace AICountsManager;

internal static class ProviderIds
{
    public const string Codex = "codex", Antigravity = "antigravity", Claude = "claude", Cursor = "cursor";
    public static string Name(string id) => id == Codex ? "Codex" : id == Antigravity ? "Antigravity" : id == Claude ? "Claude" : id == Cursor ? "Cursor" : id;
    // An unsaved login is named after its person, the same way for every provider.
    public static string SessionName(string id, string? person) =>
        person?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? Name(id);
    public static string AccountTitle(string id, string account) => account == Name(id) ? account : Name(id) + " · " + account;
}

internal sealed record CurrentProviderSetting(string Id, string Name, bool Enabled);
internal sealed record ProviderQuota(string Id, string Group, string Label, double? UsedPercent, int? Minutes, long? ResetsAt)
{
    public UsageWindow Window => new(UsedPercent, Minutes, ResetsAt);
    public double? CurrentUsed => UsedAt(DateTimeOffset.UtcNow);
    internal double? UsedAt(DateTimeOffset now) =>
        UsedPercent is double v && double.IsFinite(v) && (ResetsAt is null || ResetsAt > now.ToUnixTimeSeconds()) ? Math.Clamp(v, 0, 100) : null;
}
internal sealed record ProviderUsage(string Provider, string? Identity, string Name, string? Email, string? Plan,
    string? CheckedAt, string Status, string? Error, IReadOnlyList<ProviderQuota> Quotas,
    int? HttpStatus = null, int? RetryAfterSeconds = null, bool SessionLimitNotApplicable = false, string? ProfileId = null, bool IsActive = false,
    ResetInventory? Resets = null)
{
    public static ProviderUsage Unavailable(string provider, string error) => new(provider, null, ProviderIds.Name(provider), null, null, null, "error", error, []);
    public static ProviderUsage? ReadCache(JsonElement root)
    {
        // Optional reset metadata must not invalidate otherwise readable legacy quota data.
        try
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(root.GetRawText()) as System.Text.Json.Nodes.JsonObject;
            if (node is null) return null;
            var resets = node["Resets"];
            node.Remove("Resets");
            var usage = node.Deserialize<ProviderUsage>();
            if (usage is not { Name: not null, Quotas.Count: <= 24 }
                || !usage.Quotas.All(q => q is { Id: not null, Group: not null, Label: not null })) return null;
            return usage with { Resets = resets is null ? null : ResetInventory.ReadCache(JsonSerializer.SerializeToElement(resets)) };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException) { return null; }
    }
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool IsCurrentSession => ProfileId is null && !string.IsNullOrEmpty(Identity) && Status != "disconnected" && HttpStatus is not (401 or 403);
    public bool Fresh => IsFreshAt(DateTimeOffset.UtcNow);
    internal bool IsFreshAt(DateTimeOffset now) =>
        Status == "ok" && DateTimeOffset.TryParse(CheckedAt, out var t) && QuotaDisplay.Recent(t, now)
        && Quotas.Any(q => q.UsedPercent is double used && double.IsFinite(used))
        && !Quotas.Any(q => q.UsedPercent.HasValue && q.ResetsAt <= now.ToUnixTimeSeconds());
    // Independent account capacities cannot be added. This scalar is explicitly the most-used weekly limit.
    public double? WeeklyUsed => Fresh ? Quotas.Where(q => q.Minutes == 10080).Select(q => q.CurrentUsed).Where(v => v.HasValue).DefaultIfEmpty(null).Max() : null;
}

internal sealed record UsageWindow(double? UsedPercent, int? WindowDurationMins, long? ResetsAt);

internal sealed record UsageRecord
{
    public int? HttpStatus { get; init; }
    public int? RetryAfterSeconds { get; init; }
    public string? CheckedAt { get; init; }
    public string Status { get; init; } = "never_checked";
    public string? Error { get; init; }
    public string? Email { get; init; }
    public string? PlanType { get; init; }
    public bool SessionLimitNotApplicable { get; init; }
    public UsageWindow Session { get; init; } = new(null, null, null);
    public UsageWindow Weekly { get; init; } = new(null, null, null);
    public ResetInventory? Resets { get; init; }

    public static UsageRecord Empty() => new();

    public static UsageRecord FromError(string message) => new()
    {
        CheckedAt = DateTimeOffset.UtcNow.ToString("O"),
        Status = "error",
        Error = message,
    };
}

internal sealed record ProfileState(
    string Name,
    bool IsActive,
    double? SessionUsedPercent,
    double? SessionRemainingPercent,
    string SessionResetLabel,
    double? WeeklyUsedPercent,
    double? WeeklyRemainingPercent,
    string WeeklyResetLabel,
    string UpdatedLabel,
    string Status,
    string? Error,
    string? Email,
    UsageWindow? SessionWindow = null,
    UsageWindow? WeeklyWindow = null,
    string? PlanType = null,
    bool SessionLimitNotApplicable = false,
    string? CheckedAt = null, ResetInventory? Resets = null);

internal sealed record DashboardState(
    ProfileState ActiveProfile,
    IReadOnlyList<ProfileState> Profiles,
    string SettingsSummary,
    string DataFolder,
    string LogsFolder,
    bool StrictVerification,
    string? UpdatedLabel = null, IReadOnlyList<ProviderUsage>? OtherAccounts = null, IReadOnlyList<string>? AccountOrder = null,
    bool CodexBinaryMissing = false, string? RecoveryWarning = null)
{
    public IReadOnlyList<OrderedAccount> OrderedAccounts => AccountOrdering.Resolve(Profiles, OtherAccounts, AccountOrder);
}

internal enum SwitchProfileStatus
{
    Success,
    CodexStillRunning,
    RequiresReauthentication,
    RestartFailed,
    Failed,
}

internal sealed record SwitchProfileResult(
    SwitchProfileStatus Status,
    string Message,
    string? PreviousProfile,
    string TargetProfile,
    bool CodexWasRestarted = false);

internal enum AccountActivationStatus { Success, ClientRunning, ReauthenticationRequired, RestartFailed, Failed }
internal sealed record AccountActivationResult(AccountActivationStatus Status, string Message,
    string? PreviousAccount, string TargetAccount, bool ClientRestarted = false)
{
    internal static AccountActivationResult FromCodex(SwitchProfileResult result) => new(result.Status switch
    {
        SwitchProfileStatus.Success => AccountActivationStatus.Success,
        SwitchProfileStatus.CodexStillRunning => AccountActivationStatus.ClientRunning,
        SwitchProfileStatus.RequiresReauthentication => AccountActivationStatus.ReauthenticationRequired,
        SwitchProfileStatus.RestartFailed => AccountActivationStatus.RestartFailed,
        _ => AccountActivationStatus.Failed
    }, result.Message, result.PreviousProfile, result.TargetProfile, result.CodexWasRestarted);
    internal SwitchProfileResult ToCodex() => new(Status switch
    {
        AccountActivationStatus.Success => SwitchProfileStatus.Success,
        AccountActivationStatus.ClientRunning => SwitchProfileStatus.CodexStillRunning,
        AccountActivationStatus.ReauthenticationRequired => SwitchProfileStatus.RequiresReauthentication,
        AccountActivationStatus.RestartFailed => SwitchProfileStatus.RestartFailed,
        _ => SwitchProfileStatus.Failed
    }, Message, PreviousAccount, TargetAccount, ClientRestarted);
}

// Display metadata only. Provider grant identifiers are redemption handles and must not be persisted.
internal sealed record AvailableReset(string Kind, string Label, string Scope, int Count,
    DateTimeOffset? ExpiresAtUtc, bool ExpiryKnown = true, bool? UsableNow = null);

internal sealed record ResetInventory(int? AvailableCount, IReadOnlyList<AvailableReset> Items,
    DateTimeOffset CheckedAtUtc, string Status = "ok", bool DetailsComplete = true,
    int? HttpStatus = null, int? RetryAfterSeconds = null)
{
    public static ResetInventory Unknown(DateTimeOffset now, int? status = null, int? retry = null) =>
        new(null, [], now, "unknown", false, status, retry);
    public ResetInventory Stale() => this with { Status = "stale" };
    public IReadOnlyList<AvailableReset> ActiveItems(DateTimeOffset now) => (Items ?? [])
        .Where(i => i is not null && i.Count is > 0 and <= 10000 && (i.ExpiresAtUtc is null || i.ExpiresAtUtc > now))
        .OrderBy(i => i.ExpiresAtUtc ?? DateTimeOffset.MaxValue).Take(200).ToArray();
    public int? CountAt(DateTimeOffset now) => AvailableCount is >= 0 and <= 10000
        ? Math.Max(0, AvailableCount.Value - (Items ?? []).Where(i => i is not null && i.Count is > 0 and <= 10000
            && i.ExpiresAtUtc <= now).Sum(i => i.Count)) : null;
    public static ResetInventory? Merge(ResetInventory? reading, ResetInventory? previous)
    {
        // Both the current-session cache and the saved profile may have a reading.
        // A placeholder from the first cache must not erase a confirmed total in the second.
        if (previous is null || reading?.Status is "ok" or "unsupported") return reading;
        if (reading?.Status == "stale" && reading.AvailableCount is not null
            && (previous.AvailableCount is null || reading.CheckedAtUtc >= previous.CheckedAtUtc)) return reading;
        if (previous.AvailableCount is null && (previous.Items.Count == 0 || reading?.Items.Count > 0)) return reading ?? previous;
        return previous.Stale() with { HttpStatus = reading?.HttpStatus, RetryAfterSeconds = reading?.RetryAfterSeconds };
    }
    public static ResetInventory? ReadCache(JsonElement value)
    {
        try
        {
            var result = value.Deserialize<ResetInventory>();
            return result is { Items.Count: <= 200 } && (result.AvailableCount is null or >= 0 and <= 10000)
                && result.Status is "ok" or "stale" or "unknown" or "unsupported" && result.Items.All(i => i is not null && i.Count is > 0 and <= 10000
                && i.Label is { Length: <= 120 } && i.Scope is { Length: <= 200 }) ? result : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { return null; }
    }
}

internal sealed record TokenDay(string Date, IReadOnlyDictionary<string, long> Models)
{
    public long Total => Models.Values.Aggregate(0L, (a, b) => b > 0 && a > long.MaxValue - b ? long.MaxValue : a + b);
}
internal sealed record TokenHistorySnapshot(IReadOnlyList<TokenDay> Days, bool Partial, string? UpdatedAt, string? Error,
    bool CatchingUp = false, IReadOnlyDictionary<string, TokenHistorySnapshot>? Sources = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlySet<DateOnly>? CoveredDays = null)
{
    internal const int RetentionDays = 365;
    public static TokenHistorySnapshot Empty { get; } = new([], false, null, null);
}

internal static class ProviderHistory
{
    public static TokenHistorySnapshot Merge(TokenHistorySnapshot codex, TokenHistorySnapshot antigravity)
    {
        return Merge(new Dictionary<string, TokenHistorySnapshot> { [ProviderIds.Codex] = codex, [ProviderIds.Antigravity] = antigravity });
    }
    public static TokenHistorySnapshot Merge(IReadOnlyDictionary<string, TokenHistorySnapshot> sources)
    {
        var days = sources.SelectMany(s => s.Value.Days.Select(d => (Source: s.Key, Day: d))).GroupBy(e => e.Day.Date)
            .Select(g => new TokenDay(g.Key, g.SelectMany(e => e.Day.Models.Select(m => (Name: ProviderIds.Name(e.Source) + " · " + m.Key, m.Value)))
                .GroupBy(m => m.Name).ToDictionary(m => m.Key, m => (long)Math.Min(long.MaxValue, m.Sum(v => (decimal)v.Value)))))
            .OrderBy(d => d.Date).ToArray();
        return new(days, sources.Values.Any(s => s.Partial), sources.Values.Select(s => s.UpdatedAt).FirstOrDefault(t => t is not null),
            sources.Values.Select(s => s.Error).FirstOrDefault(e => e is not null), sources.Values.Any(s => s.CatchingUp), sources);
    }
}
