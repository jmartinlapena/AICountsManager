using System.Globalization;

namespace AICountsManager;

internal static class TrayTooltip
{
    private const int MaxLength = 127; // NotifyIcon.Text on .NET 6+ (UTF-16).
    private const string Separator = " · ";
    private const string NoData = "sin datos";

    internal static string Format(IReadOnlyList<CurrentProviderSetting> providers, IReadOnlyList<ProviderUsage> accounts,
        string? codexName = null, double? session = null, double? weekly = null)
    {
        var rows = new List<(string Name, string Balance)>(4);
        foreach (var provider in providers)
        {
            if (!provider.Enabled) continue;
            if (provider.Id == ProviderIds.Codex)
            {
                if (!string.IsNullOrWhiteSpace(codexName))
                    rows.Add((SingleLine(codexName), PrimaryWindow(session, weekly)));
                continue;
            }
            var account = accounts.FirstOrDefault(a => a.Provider == provider.Id && a.IsActive)
                ?? accounts.FirstOrDefault(a => a.Provider == provider.Id && a.ProfileId is null && !string.IsNullOrEmpty(a.Identity)
                    && a.Status != "disconnected" && a.HttpStatus is not (401 or 403));
            if (account is null) continue;
            var name = string.IsNullOrWhiteSpace(account.Name) ? provider.Name : account.Name;
            rows.Add((SingleLine(name), Balance(account)));
        }
        if (rows.Count == 0) return "AICountsManager";
        var suffix = "";
        var nameBudget = MaxLength - (rows.Count - 1) * Environment.NewLine.Length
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
        return string.Join(Environment.NewLine, rows.Select(row =>
            Shorten(row.Name, width) + Separator + row.Balance)) + suffix;
    }

    private static string Balance(ProviderUsage account)
    {
        if (account.Provider == ProviderIds.Cursor)
        {
            if (account.Quotas.FirstOrDefault(q => q.Id == "cycle")?.CurrentUsed is double cycle)
                return UsagePresentation.Percent(100 - cycle);
            var pool = account.Quotas.Where(q => (q.Id is "auto" or "api") && q.CurrentUsed.HasValue)
                .MaxBy(q => q.CurrentUsed);
            return pool?.CurrentUsed is double used ? UsagePresentation.Percent(100 - used) : NoData;
        }
        // Prefer an account-wide limit. For independent model groups, report the tightest valid window.
        double? Remaining(int minutes) => 100 - account.Quotas.Where(q => q.Minutes == minutes).Max(q => q.CurrentUsed);
        var weekly = account.Quotas.FirstOrDefault(q => q.Id == "seven_day")?.CurrentUsed;
        return PrimaryWindow(account.SessionLimitNotApplicable ? null : Remaining(UsageWindowClassifier.SessionDurationMins),
            weekly.HasValue ? 100 - weekly : Remaining(UsageWindowClassifier.WeeklyDurationMins));
    }

    private static string PrimaryWindow(double? session, double? weekly)
    {
        if (session is double s && double.IsFinite(s)) return "Sesión " + UsagePresentation.Percent(s);
        return weekly is double w && double.IsFinite(w) ? "Semanal " + UsagePresentation.Percent(w) : NoData;
    }

    private static string SingleLine(string name) => name.ReplaceLineEndings(" ").Replace('\0', ' ').Trim();

    private static string Shorten(string name, int width) => name.Length <= width ? name
        : name[..StringInfo.ParseCombiningCharacters(name).Last(index => index < width)] + "…";
}
