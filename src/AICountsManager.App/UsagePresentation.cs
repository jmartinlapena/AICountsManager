namespace AICountsManager;

internal sealed record QuotaPace(double ExpectedRemaining, double ProjectedUsed, double? SecondsToEmpty, double DailyBudget)
{
    public static double? WeeklyReference(UsageWindow window, DateTimeOffset now)
    {
        if (window.WindowDurationMins != 10080 || window.ResetsAt is not long reset
            || window.UsedPercent is not double used || !double.IsFinite(used)) return null;
        var left = reset - now.ToUnixTimeSeconds();
        return left > 0 && left <= 604800 ? left / 604800d * 100 : null;
    }
    public static QuotaPace? Calculate(UsageWindow window, DateTimeOffset now)
    {
        if (WeeklyReference(window, now) is not double reference) return null;
        double used = window.UsedPercent!.Value, left = window.ResetsAt!.Value - now.ToUnixTimeSeconds(), duration = 604800;
        var elapsed = duration - left;
        // A very young window does not provide a useful rate estimate.
        if (elapsed < Math.Max(300, duration * .03)) return null;
        used = Math.Clamp(used, 0, 100);
        var rate = used / elapsed;
        return new QuotaPace(reference, used + rate * left,
            rate > 0 ? (100 - used) / rate : null, (100 - used) / (left / 86400));
    }
}

internal static class UsagePresentation
{
    internal const string UnknownQuotaError = "No se ha podido actualizar";
    internal static string Latest(IEnumerable<string?> timestamps, DateTimeOffset? at = null)
    {
        var now = at ?? DateTimeOffset.UtcNow;
        var limit = now.AddMinutes(1);
        DateTimeOffset? latest = null;
        foreach (var value in timestamps)
            if (DateTimeOffset.TryParse(value, out var stamp) && stamp <= limit && (latest is null || stamp > latest))
                latest = stamp;
        return FormatRelative(latest?.ToString("O"), now);
    }
    internal static string FormatRelative(string? checkedAt, DateTimeOffset? at = null)
    {
        var now = at ?? DateTimeOffset.UtcNow;
        if (!DateTimeOffset.TryParse(checkedAt, out var time) || time > now.AddMinutes(1))
        {
            return "Sin datos recientes";
        }
        var delta = now - time;
        if (delta.TotalMinutes < 1)
        {
            return "Actualizado ahora";
        }
        if (delta.TotalMinutes < 60)
        {
            return $"Hace {Math.Max(1, (int)delta.TotalMinutes)} min";
        }
        if (delta.TotalHours < 24)
        {
            return $"Hace {(int)delta.TotalHours} h";
        }
        return delta.TotalDays < 2 ? "Hace 1 día" : $"Hace {(int)delta.TotalDays} días";
    }

    public static string Percent(double value) => double.IsFinite(value) ? $"{Math.Clamp(value, 0, 100):0}%" : "—";
    public static string Forecast(QuotaPace pace) => pace.ProjectedUsed > 100 && pace.SecondsToEmpty is double seconds
        ? "⚠ Límite en " + Duration(seconds)
        : $"≈{Math.Max(0, 100 - pace.ProjectedUsed):0}% al reset";
    public static string Countdown(long? reset, DateTimeOffset now)
    {
        if (reset is null) return "Sin fecha";
        try
        {
            var seconds = DateTimeOffset.FromUnixTimeSeconds(reset.Value).ToUnixTimeSeconds() - now.ToUnixTimeSeconds();
            return seconds <= 0 ? "Pendiente de actualizar" : "Reinicio en " + Duration(seconds);
        }
        catch (ArgumentOutOfRangeException) { return "Sin fecha"; }
    }
    public static string Duration(double seconds)
    {
        if (seconds < 60) return "<1 min";
        if (seconds < 3600) return $"{(int)(seconds / 60)} min";
        var span = TimeSpan.FromSeconds(Math.Min(seconds, TimeSpan.MaxValue.TotalSeconds / 2));
        return span.TotalDays >= 1 ? $"{(int)span.TotalDays}d {span.Hours}h" : $"{(int)span.TotalHours}h {span.Minutes}m";
    }
    public static string Tokens(long count) => count >= 1_000_000_000 ? $"{count / 1e9:0.##}B"
        : count >= 1_000_000 ? $"{count / 1e6:0.##}M" : count >= 1000 ? $"{count / 1e3:0.#}k" : count.ToString("N0");
}

internal enum QuotaResetNotice { None, Expected, Unused }
internal enum QuotaSeverity { Normal, Warning, Critical }

// All account cards use the same display calculations. Provider adapters only supply data.
internal sealed record QuotaDisplay(double? Remaining, string RemainingText, string? ResetText, double? Reference, QuotaPace? Pace,
    QuotaResetNotice ResetNotice = QuotaResetNotice.None)
{
    public QuotaSeverity Severity => Remaining is double r
        ? r <= 10 ? QuotaSeverity.Critical : (r <= 20 || AtRisk) ? QuotaSeverity.Warning : QuotaSeverity.Normal
        : QuotaSeverity.Normal;
    internal static bool Recent(DateTimeOffset observed, DateTimeOffset now) =>
        observed <= now.AddMinutes(1) && now - observed < TimeSpan.FromMinutes(15);
    internal static QuotaResetNotice ResetState(UsageWindow? window, bool fresh, DateTimeOffset now, string? checkedAt)
    {
        if (window?.WindowDurationMins is not (300 or 10080) || window.ResetsAt is not long reset
            || reset <= 0 || reset > DateTimeOffset.MaxValue.ToUnixTimeSeconds()) return QuotaResetNotice.None;
        // An elapsed window can only show a pending reset until the next reading.
        if (reset <= now.ToUnixTimeSeconds()) return QuotaResetNotice.Expected;
        if (!fresh || window.UsedPercent != 0) return QuotaResetNotice.None;
        var observed = now;
        if (checkedAt is not null && !DateTimeOffset.TryParse(checkedAt, out observed)) return QuotaResetNotice.None;
        if (!Recent(observed, now)) return QuotaResetNotice.None;
        // Compare the full window with its observation time, not with the rounded label or the clock tick.
        return Math.Abs(reset - observed.ToUnixTimeSeconds() - window.WindowDurationMins.Value * 60L) <= 60
            ? QuotaResetNotice.Unused : QuotaResetNotice.None;
    }
    public string ForecastText => Pace is null ? "" : UsagePresentation.Forecast(Pace);
    public bool AtRisk => Pace?.ProjectedUsed > 100;
    public double FillWidth(double width) => Math.Max(0, width * Math.Clamp(Remaining ?? 0, 0, 100) / 100);
    public double MarkerOffset(double width) => Math.Max(0, (width - 2) * (Reference ?? 0) / 100);
    public static QuotaDisplay Create(UsageWindow? window, double? remaining, bool fresh, DateTimeOffset now, string? checkedAt = null) => new(
        remaining, remaining is double value ? UsagePresentation.Percent(value) : "Sin datos",
        window is null ? null : UsagePresentation.Countdown(window.ResetsAt, now),
        window is not null && fresh ? QuotaPace.WeeklyReference(window, now) : null,
        window is not null && fresh ? QuotaPace.Calculate(window, now) : null,
        ResetState(window, fresh, now, checkedAt));
}
