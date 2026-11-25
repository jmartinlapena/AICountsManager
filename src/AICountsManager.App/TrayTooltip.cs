using System.Globalization;

namespace AICountsManager;

internal static class TrayTooltip
{
    private const int MaxLength = 127; // NotifyIcon.Text on .NET 6+ (UTF-16).
    private const string Separator = " · ";
    private const string NoData = "sin datos";

    internal static string Format(string? codexName, double? session, double? weekly, IReadOnlyList<ProviderUsage> accounts)
    {
        var rows = new List<(string Name, string Balance)>(4);
        if (!string.IsNullOrWhiteSpace(codexName))
            rows.Add((SingleLine(codexName), Windows(session, weekly)));
        var providers = accounts.GroupBy(a => a.Provider).OrderBy(group => group.Key switch
        {
            ProviderIds.Antigravity => 0, ProviderIds.Claude => 1, ProviderIds.Cursor => 2, _ => 3
        });
        foreach (var group in providers)
        {
            var account = group.FirstOrDefault(a => a.IsActive)
                ?? group.FirstOrDefault(a => a.ProfileId is null && !string.IsNullOrEmpty(a.Identity)
                    && a.Status != "disconnected" && a.HttpStatus is not (401 or 403));
            if (account is null) continue;
            var name = account.Name;
            var providerName = ProviderIds.Name(group.Key);
            if (string.IsNullOrWhiteSpace(name) || (account.ProfileId is null && name == providerName))
                name = account.Email ?? providerName;
            rows.Add((SingleLine(name), Balance(account)));
        }
        if (rows.Count == 0) return "AICountsManager";
        if (rows.Count == 1)
            rows[0] = (rows[0].Name, rows[0].Balance.Replace("%", " %"));

        var prefix = rows.Count > 1 ? "Restante" + Environment.NewLine : "";
        var suffix = rows.Count == 1 && rows[0].Balance != NoData ? " restante" : "";
        var nameBudget = MaxLength - prefix.Length - suffix.Length - (rows.Count - 1) * Environment.NewLine.Length
            - rows.Sum(row => Separator.Length + row.Balance.Length);
        if (nameBudget < rows.Count)
        {
            // Future providers can exceed the shell's capacity even with one character per name.
            suffix = Environment.NewLine + "…";
            nameBudget -= suffix.Length;
            while (nameBudget < rows.Count)
            {
                nameBudget += Separator.Length + rows[^1].Balance.Length + Environment.NewLine.Length;
                rows.RemoveAt(rows.Count - 1);
            }
        }
        // Share the space among identifiers, keeping every percentage and short name intact.
        var width = Math.Min(MaxLength, rows.Max(row => row.Name.Length));
        while (rows.Sum(row => Math.Min(row.Name.Length, width)) > nameBudget) width--;
        return prefix + string.Join(Environment.NewLine, rows.Select(row =>
            Shorten(row.Name, width) + Separator + row.Balance)) + suffix;
    }

    private static string Balance(ProviderUsage account)
    {
        if (account.Provider == ProviderIds.Cursor)
        {
            if (account.Quotas.FirstOrDefault(q => q.Id == "cycle")?.CurrentUsed is double cycle)
                return UsagePresentation.Percent(100 - cycle) + " ciclo";
            var pool = account.Quotas.Where(q => (q.Id is "auto" or "api") && q.CurrentUsed.HasValue)
                .MaxBy(q => q.CurrentUsed);
            return pool?.CurrentUsed is double used ? UsagePresentation.Percent(100 - used) + (pool.Id == "api" ? " API" : " auto") : NoData;
        }
        // Prefer an account-wide limit. For independent model groups, report the tightest valid window.
        double? Remaining(int minutes) => 100 - account.Quotas.Where(q => q.Minutes == minutes).Max(q => q.CurrentUsed);
        var weekly = account.Quotas.FirstOrDefault(q => q.Id == "seven_day")?.CurrentUsed;
        return Windows(account.SessionLimitNotApplicable ? null : Remaining(UsageWindowClassifier.SessionDurationMins),
            weekly.HasValue ? 100 - weekly : Remaining(UsageWindowClassifier.WeeklyDurationMins));
    }

    private static string Windows(double? session, double? weekly)
    {
        var shortWindow = session is double s && double.IsFinite(s) ? UsagePresentation.Percent(s) + " 5 h" : null;
        var longWindow = weekly is double w && double.IsFinite(w) ? UsagePresentation.Percent(w) + " semanal" : null;
        if (shortWindow is null) return longWindow ?? NoData;
        return longWindow is null ? shortWindow : shortWindow + ", " + longWindow;
    }

    private static string SingleLine(string name) => name.ReplaceLineEndings(" ").Replace('\0', ' ').Trim();

    private static string Shorten(string name, int width) => name.Length <= width ? name
        : name[..StringInfo.ParseCombiningCharacters(name).Last(index => index < width)] + "…";
}
