namespace AICountsManager;

// The login Codex is using right now, shown without saving it, as Claude's current session is.
// Saving only happens when the user adds another account.
internal sealed partial class AICountsManagerService
{
    private volatile ProviderUsage? _codexCurrent;

    private void TrackCurrentSession(AuthSnapshot? live, bool saved)
    {
        if (live is null || saved || !live.Identity.IsUsable) _codexCurrent = null;
        else if (_codexCurrent?.Identity != live.Identity.Fingerprint)
            _codexCurrent = new(ProviderIds.Codex, live.Identity.Fingerprint, ProviderIds.SessionName(ProviderIds.Codex, live.PersonName),
                live.Identity.Email, null, null, "stale", null, []);
    }

    // Called under the usage gate, only when no saved profile is active. Never writes credentials.
    private async Task RefreshCurrentSessionAsync(CancellationToken token)
    {
        if (_pendingCodex is not null || !File.Exists(_paths.ActiveAuthPath)) { _codexCurrent = null; return; }
        if (DateTimeOffset.UtcNow < _codexRetryAfter) return;
        try
        {
            var live = await StableAuthFile.ReadAsync(_paths.ActiveAuthPath, cancellationToken: token);
            TrackCurrentSession(live, await _profiles.FindByIdentityAsync(live, token) is not null);
            if (_codexCurrent is null) return;
            var usage = await ReadCodexUsageAsync(live, token);
            ApplyCodexRetryAfter(usage);
            // The login may have changed while the query was in flight.
            if (_codexCurrent is not { } current || current.Identity != live.Identity.Fingerprint) return;
            _codexCurrent = usage.Status != "ok" && current.Quotas.Count != 0
                ? current with { Status = "stale", Error = usage.Error, HttpStatus = usage.HttpStatus, RetryAfterSeconds = usage.RetryAfterSeconds, Resets = current.Resets?.Stale() }
                : current with
                {
                    Email = usage.Email ?? current.Email, Plan = usage.PlanType, CheckedAt = usage.CheckedAt, Status = BuildStatus(usage),
                    Error = usage.Error, Quotas = CodexQuotas(usage), HttpStatus = usage.HttpStatus, RetryAfterSeconds = usage.RetryAfterSeconds,
                    SessionLimitNotApplicable = usage.SessionLimitNotApplicable, Resets = usage.Resets
                };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            if (_codexCurrent is { } current)
                _codexCurrent = current with { Status = current.Quotas.Count == 0 ? "error" : "stale", Error = QuotaFailure.FromException(ex) };
            Log("No se pudo consultar la sesión actual de Codex.", ex);
        }
        finally { NotifyStateChanged(); }
    }

    private static IReadOnlyList<ProviderQuota> CodexQuotas(UsageRecord usage) =>
    [
        new("session", "Codex", "Sesión · 5 h", usage.Session.UsedPercent, usage.Session.WindowDurationMins, usage.Session.ResetsAt),
        new("weekly", "Codex", "Semanal", usage.Weekly.UsedPercent, usage.Weekly.WindowDurationMins, usage.Weekly.ResetsAt),
    ];

    private IReadOnlyList<ProviderUsage> CurrentCodexCards()
    {
        if (!CodexEnabled || _pendingCodex is not null || !string.IsNullOrWhiteSpace(_profiles.LoadAppConfig().ActiveProfile)) return [];
        var profiles = _profiles.ListProfiles();
        if (File.Exists(_paths.ActiveAuthPath))
            return _codexCurrent is { } current && !profiles.Any(p => p.IdentityFingerprint == current.Identity) ? [current] : [];
        // Codex has been used here but keeps no session file, for example when it stores it in the system keychain.
        return profiles.Count == 0 && File.Exists(_paths.CodexConfigPath)
            ? [ProviderUsage.Unavailable(ProviderIds.Codex, "Inicia sesión en Codex y actualiza. Si ya la has iniciado, usa Ajustes → Guardar sesiones en archivo.")
                with { Status = "disconnected" }]
            : [];
    }
}
