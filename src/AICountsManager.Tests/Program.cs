using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AICountsManager;

namespace AICountsManager.Tests;

internal static partial class Program
{
    private static readonly (string Name, Func<Task> Run)[] Tests =
    [
        ("review keeps all accounts in order and includes them in the footer", ReviewAllAccountsAsync),
        ("review shares translucent Windows color across the dashboard, accounts and settings", ReviewPanelMaterialAsync),
        ("review matches the Windows taskbar tint with and without transparency", ReviewTaskbarTintAsync),
        ("review turns the panel solid while Windows energy saver is on", ReviewEnergySaverAsync),
        ("review keeps month, year and day selectors legible across accents and high contrast", ReviewCalendarSelectorsAsync),
        ("review uses available saved sessions without bypassing Claude rate limits", ReviewClaudeClosedLimitsAsync),
        ("review restores only meaningful Claude readings and dates inactive profiles after restart", ReviewClaudeReopenAsync),
        ("review reads resets with Claude closed, retains missing data and respects a confirmed zero", ReviewClaudeClosedAsync),
        ("review uses Desktop for expired Code and rejects organization changes", ReviewClaudeClosedFallbackAsync),
        ("review runs a manual saved-account query after a concurrent live update", ReviewClaudeManualOverlapAsync),
        ("review distinguishes missing, partial, cached and expired Claude resets", ReviewClaudeResetDisplayAsync),
        ("review preserves known resets across incomplete cache layers", ReviewResetCachePriorityAsync),
        ("review preserves quota positions and existing WPF controls on refresh", ReviewSharedMetersAsync),
        ("review uses one clock for card countdowns, expired sessions and the footer", ReviewPanelClockAsync),
        ("review reserves Claude enrollment names while another profile is renamed", ReviewClaudePendingNameAsync),
        ("review removes obsolete Claude quota data while keeping managed backups", ReviewClaudeDeletionAsync),
        ("review bounds optional Claude profile responses without bypassing identity checks", ReviewClaudeOptionalProfileAsync),
        ("review honors rate limits from secondary Claude queries", ReviewClaudeProfileThrottleAsync),
        ("review distinguishes a missing Codex history source from an observed zero", ReviewMissingCodexHistoryAsync),
        ("review preserves the previous Cursor week when an event cannot be parsed", ReviewCursorBrokenEventAsync),
        ("review hides previous Cursor history when a session changes during a failed request", ReviewCursorInterruptedIdentityAsync),
        ("review detaches failed Cursor quota requests from a replaced session while honoring the wait", ReviewCursorQuotaSessionAsync),
        ("review skips follow-up requests after the client replaces its session", ReviewClientFollowupAsync),
        ("review rejects overlapping Cursor events when the reported total does not match", ReviewCursorOverlapAsync),
        ("review recovers a malformed Cursor day from a new complete response", ReviewCursorNullCacheAsync),
        ("review preserves an unreadable configuration and warns before enabling Codex", ReviewBrokenConfigAsync),
        ("review fails closed on malformed provider preferences without blocking healthy providers", ReviewProviderPreferencesAsync),
        ("review preserves a damaged Claude preference file on attempted activation", ReviewClaudePreferencesAsync),
        ("review validates Codex toggles including legacy key styles", ReviewConfigSwitchesAsync),
        ("review preserves a broken enrollment and keeps the remaining panel available", ReviewBrokenEnrollmentAsync),
        ("review bounds both application logs", ReviewMainLogLimitAsync),
        ("review keeps text actions readable with light and dark Windows accents", ReviewAccentContrastAsync),
        ("review preserves the order of named Claude profiles across reloads", ReviewOrderRoundTripAsync),
        ("review isolates malformed quota cache entries per account", ReviewCacheIsolationAsync),
        ("review only uses visible accounts for the last reading", ReviewReadingsAsync),
        ("review distinguishes expired and future readings from fresh usage", ReviewFreshnessAsync),
        ("review bounds Codex responses without discarding valid quota metadata", ReviewBoundedHttpAsync),
        ("review honors Antigravity Retry-After across provider reconnection", ReviewCloudBackoffAsync),
        ("review avoids displaying another Antigravity identity during outages", ReviewCloudIdentityAsync),
        ("review rejects invalid provider caches before rendering", ReviewProviderCacheShapeAsync),
        ("metrics cards fit their content and the sole provider remains collapsible", MetricsCompactAsync),
        ("metrics calendar distinguishes realistic daily totals across the retained history", MetricsHeatAsync),
        ("metrics distinguish partial coverage and handle retained cross-year periods", MetricsCoverageAsync),
        ("metrics navigation has no I/O and F5 preserves the shared week", MetricsNavigationIoAsync),
        ("metrics selectors use readable themes and Codex owns its colors", MetricsAppearanceAsync),
        ("metrics shared dialog surface preserves editing, default action and cancellation", WidgetDialogsAsync),
        ("metrics main and settings use the same verified DWM material and accessible fallback", MetricsMaterialAsync),
        ("review validates Codex destinations, rejects empty quotas and shows weekly tray balance", ReviewCodexQuotaAsync),
        ("review scopes rate limits by provider and shares manual and automatic Codex backoff", ReviewProviderBackoffAsync),
        ("review keeps Claude quota readings and backoff isolated by account", ReviewClaudeBackoffAsync),
        ("review isolates a corrupt Claude index and reserves space before enrollment", ReviewClaudeIndexAsync),
        ("review updates known Claude history at capacity and reclaims expired entries", ReviewClaudeHistoryCapacityAsync),
        ("review opens the existing flyout on request and only updates the tray while hidden", ReviewTrayAsync),
        ("tray shows each active card title with its primary remaining quota", TrayProviderLimitsAsync),
        ("quota feedback hides empty inventories and highlights only expirations within seven days", QuotaFeedbackExpiryAsync),
        ("quota feedback distinguishes transport, authentication, service and cancellation across providers", QuotaFeedbackTransportAsync),
        ("quota feedback preserves cached quotas and resets during connection failures", QuotaFeedbackCacheAsync),
        ("quota feedback reuses the existing single-line account notices", QuotaFeedbackNoticeAsync),
        ("available resets parse quantities, scopes, expirations and provider inventories", AvailableResetParsingAsync),
        ("available reset queries preserve quotas, cancellation and provider backoff", AvailableResetTransportAsync),
        ("available reset caches preserve account isolation and legacy quotas", AvailableResetCacheAsync),
        ("available reset Retry-After stops and throttles account batches", AvailableResetBackoffAsync),
        ("available resets update every saved Codex and Claude account without switching", AvailableResetBulkAsync),
        ("available reset disclosure is shared, stable and uses current local time", AvailableResetUiAsync),
        ("Claude and Cursor quotas preserve provider units and reset periods", ClientQuotaParsingAsync),
        ("Claude OAuth and Cursor Connect/REST use current read-only session", ClientQuotaTransportAsync),
        ("client credentials and SQLite state remain unmodified", ClientCredentialReadOnlyAsync),
        ("disabled clients do no work and Retry-After is respected", ClientDisabledAndRateLimitAsync),
        ("client failures are bounded, cancellable and do not rotate tokens", ClientFailureBoundariesAsync),
        ("Claude history is incremental and deduplicates partial messages", ClaudeIncrementalHistoryAsync),
        ("Cursor history obeys cooldown and isolates accounts and providers", CursorHistoryIsolationAsync),
        ("all provider display values and marker positions match Codex", ProviderDisplayParityAsync),
        ("saved credential requests remain separate from account management", CurrentProviderBoundaryAsync),
        ("registered providers appear automatically in settings, add menu and account order", RegisteredProvidersUiAsync),
        ("Gemini first-day reference and integer labels match Codex", GeminiFirstDayAsync),
        ("weekly-only pace and forecast agree across providers", WeeklyOnlyPaceAsync),
        ("unified account order migrates, persists, renames and restores disabled providers", UnifiedOrderPersistsAsync),
        ("external accounts reorder within the same settings and dashboard list", UnifiedOrderUiAsync),
        ("direct cloud query works without app, refreshes once and follows session", CloudQuotaAsync),
        ("cloud outages, rate limits and unauthorized responses are isolated", CloudFailuresAsync),
        ("same named models and missing history remain isolated by provider", ProviderModelIsolationAsync),
        ("Antigravity exact five limits and unknown/disabled windows", AntigravityQuotaParsingAsync),
        ("Antigravity current identity is verified and loopback only", AntigravityIdentityAsync),
        ("multi-provider refresh preserves Codex credentials and isolates failures", MultiProviderRefreshAsync),
        ("provider cache never merges identities and respects disable", ProviderCacheIdentityAsync),
        ("provider registry isolates adapters and persists enablement independently", ProviderRegistryAsync),
        ("Antigravity accounting rejects malformed and undated data", AntigravityAccountingAsync),
        ("Antigravity SQLite history is incremental, read-only and persistent", AntigravitySqliteHistoryAsync),
        ("provider groups, tabs and read-only card preserve Codex UI", ProviderUiAsync),
        ("refresh survives final storage read failure and retries", RefreshStorageFailureAsync),
        ("posted tray notification contains storage failures", TrayPostedFailureAsync),
        ("disposing flyout cancels pending refresh safely", RefreshDisposalAsync),
        ("diagnostics are bounded and exclude exception messages", BoundedDiagnosticsAsync),
        ("history day selection preserves chart and updates exact totals/models", HistoryDaySelectionAsync),
        ("Business Premium uses actual tier and migrates cached quota applicability", BusinessPremiumAsync),
        ("quiet refresh retains cooldown/footer/errors without hover annotations", QuietRefreshUiAsync),
        ("plan labels and weekly-only Pro normalization", PlanNormalizationAsync),
        ("missing or ambiguous quotas do not imply unlimited sessions", MissingSessionIsNotUnlimitedAsync),
        ("plans survive cache, errors and dashboard updates", PlanCacheAndDashboardAsync),
        ("app-server preserves plan and session applicability", AppServerPlanAsync),
        ("plan badges fit and reused cards collapse and restore session", CompactPlanCardAsync),
        ("custom account order survives CRUD and switching", AccountOrderPersistsAsync),
        ("settings arrows reorder visible accounts", UiAccountOrderAsync),
        ("tray creates flyout only on demand and reopens correctly", TrayLazyFlyoutAsync),
        ("background strict polling stays read-only and lightweight", StrictPollingStaysLightAsync),
        ("UI refresh, history, settings and reopen flows", UiRefreshAndHistoryAsync),
        ("history incremental, models, restart and archive", HistoryIncrementalAsync),
        ("history partial lines and truncation", HistoryPartialLineAsync),
        ("history excludes inherited fork and subagent counters", HistoryInheritedAsync),
        ("history respects byte budget and oversized records", HistoryBudgetAsync),
        ("history handles malformed cache and token values", HistoryMalformedAsync),
        ("history local dates and calendar weeks", HistoryCalendarAsync),
        ("quota pace, daily budget and countdown", PaceAndCountdownAsync),
        ("bulk refresh bounded, read-only and isolated failures", BulkRefreshAsync),
        ("bulk refresh obeys rate limits", BulkRateLimitAsync),
        ("bulk cancellation and overlapping refresh", BulkCancellationAsync),
        ("history incremental performance", HistoryBenchmarkAsync),
        ("identity and generation", IdentityAndGenerationAsync),
        ("repository rejects credential downgrade", RepositoryRejectsDowngradeAsync),
        ("equal timestamp rotation is captured", EqualTimestampRotationIsCapturedAsync),
        ("watcher captures a refreshed generation", WatcherCapturesRefreshAsync),
        ("closed switch preserves outgoing credentials", ClosedSwitchPreservesOutgoingAsync),
        ("open Codex blocks switching without closing or restarting clients", OpenSwitchClosesAndRestartsAsync),
        ("strict invalidation restores previous account", StrictInvalidationRestoresPreviousAsync),
        ("strict refresh is captured immediately", StrictRefreshIsCapturedAsync),
        ("unknown live account is never closed or overwritten", UnknownLiveAccountIsProtectedAsync),
        ("usage refresh is credential read-only", UsageRefreshIsCredentialReadOnlyAsync),
        ("usage windows are classified by duration", UsageWindowsAreClassifiedByDurationAsync),
        ("transaction journal reconciles installed target", JournalRecoveryAsync),
        ("profile names cannot escape or alias directories", ProfileNamesAreSafeAsync),
        ("metadata cannot select a different profile", MetadataNameIsNotAuthoritativeAsync),
        ("failed verification restores missing auth", MissingAuthRollbackAsync),
        ("verification exception restores missing auth", MissingAuthExceptionRollbackAsync),
        ("profile actions complete on WinForms UI thread", UiProfileActionsAsync),
        ("expired cached window is unknown instead of full", ExpiredUsageIsUnknownAsync),
        ("usage errors preserve last successful observation", UsageErrorsPreserveObservationAsync),
        ("file mode is written outside TOML tables", FileModeIsRootSettingAsync),
        ("cards are reused and removed controls disposed", UiCardLifetimeAsync),
        ("Codex disable preserves accounts and eliminates background queries", CodexProviderToggleAsync),
        ("Codex account creation preserves and captures a different login", CodexEnrollmentCaptureAsync),
        ("Codex pending account survives restart and cancels reversibly", CodexEnrollmentRecoveryAsync),
        ("Codex account creation rejects duplicate names and the outgoing identity", CodexEnrollmentBoundariesAsync),
        ("Codex enrollment refuses running clients and preserves a concurrent completed login", CodexEnrollmentFailureAsync),
        ("Codex disabled watcher stays idle and catches up on enable", CodexDisabledWatcherAsync),
        ("Codex shows the open login and saves it only when another account is added", CodexCurrentSessionAsync),
        ("Codex current login explains a missing session and respects disable", CodexSessionStatesAsync),
        ("Claude Desktop and terminal archive round-trip preserves settings and history", ClaudeArchiveRoundTripAsync),
        ("Claude archive rolls back every interrupted write and refuses unsafe state", ClaudeArchiveRollbackAsync),
        ("Claude named accounts capture, switch, refresh, cancel and persist", ClaudeAccountsLifecycleAsync),
        ("Claude mismatched Desktop and terminal identities are preserved", ClaudeMixedIdentityAsync),
        ("Claude accounts share add menu and ordering without touching open Codex", ClaudeAccountsUiAsync),
        ("Antigravity host selection keeps active consumer and business quotas", AntigravityHostSelectionAsync),
        ("Antigravity Hub quotas keep the real Gemini balance and reset on repeated reads", AntigravityHubQuotasAsync),
        ("Antigravity host failures preserve fallback and Retry-After", AntigravityHostFallbackAsync),
        ("quota reset notices distinguish expired, unused and rounded readings", QuotaResetStatesAsync),
        ("quota reset badges are shared, static and update across provider cards", QuotaResetUiAsync),
        ("organization Codex A-B-A merges local metadata and preserves account scopes", CodexOrganizationRoundTripAsync),
        ("organization Codex switch couples metadata with credential rollback", CodexOrganizationSwitchAsync),
        ("organization Claude A-B-A merges indices without copying histories", ClaudeOrganizationRoundTripAsync),
        ("organization Claude keeps every conversation when identifiers cross", ClaudeOrganizationIdentifiersAsync),
        ("organization Claude switch is atomic and quota refresh stays independent", ClaudeOrganizationSwitchAsync),
        ("organization journal recovers all partial writes and preserves newer target edits", OrganizationRecoveryAsync),
        ("organization Codex startup reconciles interrupted changes", CodexOrganizationRecoveryAsync),
        ("organization client races defer recovery until closed", OrganizationClientRaceAsync),
        ("organization refuses ambiguous indices, outside paths and concurrent edits", OrganizationBoundariesAsync),
        ("architecture shared encrypted storage reads and writes the legacy archive format", ProtectedArchiveCompatibilityAsync),
        ("architecture initialization is asynchronous, shared and independent of caller cancellation", InitializationIsSharedAsync),
        ("architecture shutdown cancels pending initialization", InitializationShutdownAsync),
        ("architecture tray appears before locked startup recovery completes", TrayStartsBeforeRecoveryAsync),
        ("architecture common account contract preserves Codex and Claude commands", SharedAccountManagementAsync),
        ("architecture future named-account providers register without special branches", ExtensibleAccountRegistryAsync),
        ("architecture construction and initialization preserve existing account data", ConstructorPreservesSavedDataAsync),
        ("architecture named test groups survive insertion and reordering", NamedTestGroupsStableAsync),
        ("Claude Desktop selection respects accounts, expiry and logout", ClaudeDesktopSelectionAsync),
        ("install locations find a runnable Codex for Store, desktop, npm and PATH installs", CodexLocationsAsync),
        ("install locations follow Claude Desktop across package layouts", ClaudeLocationsAsync),
        ("install locations keep Claude recovery working after the profile moves", ClaudeMovedProfileAsync),
        ("Claude Desktop Windows storage stays read-only and falls back from CLI", ClaudeDesktopStorageAsync),
        ("Claude Desktop verifies live account and organization", ClaudeDesktopIdentityAsync),
    ];

    public static async Task<int> Main(string[] args)
    {
        if (args is ["--render-metrics", var metricsOutput]) { await RenderMetricsAsync(metricsOutput); return 0; }
        if (args is ["--metrics-tests"])
        {
            foreach (var test in Tests.Where(t => t.Name.StartsWith("metrics ", StringComparison.Ordinal) || t.Run.Method.Name == nameof(HistoryDaySelectionAsync)))
            {
                try { await test.Run(); Console.WriteLine("PASS " + test.Name); }
                catch (Exception ex) { Console.WriteLine(ex); return 1; }
            }
            return 0;
        }
        if (args is ["--quota-feedback-tests"])
        {
            try { foreach (var t in Tests.Where(t => t.Name.StartsWith("quota feedback", StringComparison.Ordinal))) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
            catch (Exception ex) { Console.Error.WriteLine("FAIL " + ex.Message); return 1; }
        }
        if (args is ["--render-quota-feedback", var feedbackOutput]) { await RenderQuotaFeedbackAsync(feedbackOutput); return 0; }
        if (args is ["--available-reset-tests"]) { foreach (var t in Tests.Where(t => t.Name.StartsWith("available reset", StringComparison.Ordinal))) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
        if (args is ["--render-available-resets", var resetOutput]) { await RenderAvailableResetsAsync(resetOutput); return 0; }
        if (args is ["--measure-available-resets", var resetMeasurement]) { await MeasureAvailableResetsAsync(resetMeasurement); return 0; }
        if (args is ["--probe-organization-copies", var codexCopyHome, var claudeCopyHome, var orgReport]) { await ProbeOrganizationCopiesAsync(codexCopyHome, claudeCopyHome, orgReport); return 0; }
        if (args is ["--architecture-tests"]) { foreach (var t in SelectTestGroup("architecture")) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
        if (args is ["--organization-tests"]) { foreach (var t in SelectTestGroup("organization")) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
        if (args is ["--render-reset-badges", var imagePath]) { await RenderQuotaResetAsync(imagePath); return 0; }
        if (args is ["--reset-tests"]) { foreach (var t in SelectTestGroup("reset")) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
        if (args is ["--probe-claude-archive", var archiveSource]) { await ProbeRealClaudeArchiveAsync(archiveSource); return 0; }
        if (args is ["--measure-claude-idle", var idleOutput]) { await MeasureManagedClaudeIdleAsync(idleOutput); return 0; }
        if (args is ["--claude-account-tests"]) { foreach (var t in SelectTestGroup("claude-accounts")) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
        if (args is ["--account-flow-tests"]) { foreach (var t in SelectTestGroup("account-flow")) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
        if (args is ["--probe-claude-desktop", var desktop]) { await ProbeClaudeDesktopAsync(desktop); return 0; }
        if (args is ["--claude-desktop-tests"]) { foreach (var t in SelectTestGroup("claude-desktop")) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
        if (args is ["--render-gemini-first-day", var geminiImage]) { await RenderGeminiFirstDayAsync(geminiImage); return 0; }
        if (args is ["--probe-refresh-storage-failure"]) { await RefreshStorageFailureAsync(); return 0; }
        if (args is ["--probe-tray-providers"]) { await ProbeTrayRefreshAsync(antigravity: true); return 0; }
        if (args is ["--measure-providers", var measurement]) { await MeasureUiResourcesAsync(measurement, true); return 0; }
        if (args is ["--client-tests"]) { foreach (var t in SelectTestGroup("client")) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
        if (args is ["--provider-tests"]) { foreach (var t in SelectTestGroup("provider")) { await t.Run(); Console.WriteLine("PASS " + t.Name); } return 0; }
        if (args is ["--render-providers", var folder]) { await RenderProviderUiAsync(folder); return 0; }
        if (args is ["--audit-antigravity-history", var historyCache])
        {
            var scanner = new AntigravityTokenHistory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini"), historyCache);
            var history = await scanner.RefreshAsync(default);
            Console.WriteLine(JsonSerializer.Serialize(new { Source = "Antigravity only", Rows = scanner.LastRowsRead, Days = history.Days.Count, Total = history.Days.Sum(d => d.Total), Measured = history.UpdatedAt is not null, history.Partial, history.CatchingUp })); return 0;
        }
        if (args is ["--probe-antigravity"])
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var reading = await QuotaQuery.ReadAsync(new AntigravityCloudProvider(new WindowsAntigravityCredentials(), new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false })), new CurrentQuotaRequest(), CancellationToken.None);
            Console.WriteLine(JsonSerializer.Serialize(new { reading.Status, reading.Plan, HasEmail = !string.IsNullOrWhiteSpace(reading.Email), reading.Quotas, Milliseconds = timer.ElapsedMilliseconds }));
            return reading.Status == "ok" && reading.Quotas.Count >= 4 || reading.Status == "error" && reading.Error is not null ? 0 : 1;
        }
        if (args is ["--probe-tray-refresh-live-quota"]) { await ProbeTrayRefreshAsync(true, true); return 0; }
        if (args is ["--probe-tray-refresh-live-history"]) { await ProbeTrayRefreshAsync(true); return 0; }
        if (args is ["--probe-tray-refresh"]) { await ProbeTrayRefreshAsync(); return 0; }
        if (args is ["--measure-ui", var resourceOutput]) { await MeasureUiResourcesAsync(resourceOutput); return 0; }
        if (args is ["--benchmark-history", var home, var cache])
        {
            var scanner = new TokenHistory(home, cache);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = await scanner.RefreshAsync();
            Console.WriteLine($"LOCAL HISTORY elapsed={watch.ElapsedMilliseconds}ms bytes={scanner.LastBytesRead} days={result.Days.Count} partial={result.Partial} catchingUp={result.CatchingUp} error={result.Error}");
            watch.Restart(); result = await scanner.RefreshAsync();
            Console.WriteLine($"NEXT PASS elapsed={watch.ElapsedMilliseconds}ms bytes={scanner.LastBytesRead} days={result.Days.Count} partial={result.Partial} catchingUp={result.CatchingUp} error={result.Error}");
            return 0;
        }
        if (args is ["--preview-ui"])
        {
            await PreviewUiAsync();
            return 0;
        }
        if (args is ["--render-ui", var output])
        {
            await RenderUiAsync(output);
            return 0;
        }
        if (args is ["--validate-live-readonly"])
        {
            return await ValidateLiveStoreReadOnlyAsync();
        }

        var selectedTests = args is ["--review-tests"] ? SelectTestGroup("review") : Tests;
        var failures = 0;
        foreach (var test in selectedTests)
        {
            try
            {
                await test.Run();
                Console.WriteLine($"PASS {test.Name}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {test.Name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Console.WriteLine($"{selectedTests.Length - failures}/{selectedTests.Length} tests passed");
        return failures == 0 ? 0 : 1;
    }

    private static async Task<int> ValidateLiveStoreReadOnlyAsync()
    {
        var paths = AppPaths.Build();
        if (!File.Exists(paths.ActiveAuthPath))
        {
            Console.Error.WriteLine("INVALID active auth.json is missing");
            return 1;
        }

        var live = await StableAuthFile.ReadAsync(paths.ActiveAuthPath);
        var repository = Repository(paths);
        var profiles = repository.ListProfiles();
        var valid = 0;
        var invalid = 0;
        var identityMatches = 0;
        var newestMatchingComparison = int.MinValue;
        var configuredProfileMatchesLive = false;
        var configuredProfile = repository.LoadAppConfig().ActiveProfile;
        foreach (var profile in profiles)
        {
            try
            {
                var snapshot = await repository.LoadProfileSnapshotAsync(profile.Name);
                valid++;
                if (snapshot.Identity.Matches(live.Identity))
                {
                    identityMatches++;
                    newestMatchingComparison = Math.Max(newestMatchingComparison, snapshot.CompareGenerationTo(live));
                    configuredProfileMatchesLive |= string.Equals(
                        configuredProfile,
                        profile.Name,
                        StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                invalid++;
            }
        }

        Console.WriteLine(
            $"READONLY_VALIDATION live={AuthHash.Short(live.Identity.Fingerprint)} profiles={profiles.Count} valid={valid} invalid={invalid} identity_matches={identityMatches} configured_match={configuredProfileMatchesLive} matching_generation_comparison={newestMatchingComparison}");
        return live.Identity.IsUsable && profiles.Count > 0 && invalid == 0 && identityMatches > 0 ? 0 : 1;
    }

    private static Task IdentityAndGenerationAsync()
    {
        var oldA = Snapshot("user-a", "account-a", "workspace-a", "old", 1_700_000_000);
        var newA = Snapshot("user-a", "account-a", "workspace-a", "new", 1_700_000_100);
        var accountB = Snapshot("user-b", "account-b", "workspace-b", "only", 1_700_000_050);

        Check(oldA.Identity.Matches(newA.Identity), "The same account was not matched.");
        Check(!oldA.Identity.Matches(accountB.Identity), "Different accounts were matched.");
        Check(newA.CompareGenerationTo(oldA) > 0, "A newer last_refresh was not preferred.");
        Check(oldA.CompareGenerationTo(newA) < 0, "An older last_refresh was not rejected.");
        return Task.CompletedTask;
    }

    private static async Task RepositoryRejectsDowngradeAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            paths.EnsureDirectories();
            var repository = Repository(paths);
            var older = Snapshot("user-a", "account-a", "workspace-a", "old", 1_700_000_000);
            var newer = Snapshot("user-a", "account-a", "workspace-a", "new", 1_700_000_100);
            repository.AddOrUpdateFromSnapshot("AccountA", newer);

            var before = AuthHash.Bytes(await File.ReadAllBytesAsync(repository.GetProfileAuthPath("AccountA")));
            var changed = await repository.SaveIfNewerAsync("AccountA", older);
            var after = AuthHash.Bytes(await File.ReadAllBytesAsync(repository.GetProfileAuthPath("AccountA")));

            Check(!changed, "An older generation was reported as saved.");
            Check(before == after, "An older generation replaced the stored credentials.");
            Check(Directory.GetFiles(paths.BackupsDir).Length == 0, "A no-op created a backup.");
        });
    }

    private static async Task WatcherCapturesRefreshAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            var older = Snapshot("user-a", "account-a", "workspace-a", "old", 1_700_000_000);
            var newer = Snapshot("user-a", "account-a", "workspace-a", "new", 1_700_000_100);
            SeedProfiles(paths, older, ("AccountA", older));

            using var service = CreateService(paths, startWatcher: true);
            await service.InitializeAsync();
            AtomicFile.WriteBytes(paths.ActiveAuthPath, newer.Bytes);

            var storedPath = Repository(paths).GetProfileAuthPath("AccountA");
            await EventuallyAsync(async () =>
                AuthHash.Bytes(await File.ReadAllBytesAsync(storedPath)) == newer.ContentFingerprint);
            Check(Directory.GetFiles(paths.BackupsDir).Length == 0, "Watcher refresh created a backup.");
        });
    }

    private static async Task EqualTimestampRotationIsCapturedAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            paths.EnsureDirectories();
            var repository = Repository(paths);
            var first = Snapshot("user-a", "account-a", "workspace-a", "first", 1_700_000_000);
            var rotated = Snapshot("user-a", "account-a", "workspace-a", "rotated", 1_700_000_000);
            repository.AddOrUpdateFromSnapshot("AccountA", first);

            Check(await repository.SaveIfNewerAsync("AccountA", rotated),
                "A live rotation with the same timestamp was not captured.");
            Check((await repository.LoadProfileSnapshotAsync("AccountA")).CredentialFingerprint
                    == rotated.CredentialFingerprint,
                "The equal-timestamp rotation was not persisted.");
        });
    }

    private static async Task ClosedSwitchPreservesOutgoingAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            var accountA = Snapshot("user-a", "account-a", "workspace-a", "a", 1_700_000_000);
            var accountB = Snapshot("user-b", "account-b", "workspace-b", "b", 1_700_000_010);
            SeedProfiles(paths, accountA, ("AccountA", accountA), ("AccountB", accountB));
            var process = new FakeProcessController(running: false);

            using var service = CreateService(paths, process: process);
            var result = await service.SwitchToProfileAsync("AccountB");

            Check(result.Status == SwitchProfileStatus.Success, result.Message);
            Check((await Read(paths.ActiveAuthPath)).ContentFingerprint == accountB.ContentFingerprint,
                "The target account was not installed.");
            Check((await Read(Repository(paths).GetProfileAuthPath("AccountA"))).ContentFingerprint == accountA.ContentFingerprint,
                "The outgoing account was not preserved.");
            Check(Repository(paths).LoadAppConfig().ActiveProfile == "AccountB", "ActiveProfile changed too early or not at all.");
            Check(process.CloseCalls == 0 && process.RestartCalls == 0, "A closed switch touched Codex processes.");
        });
    }

    private static async Task OpenSwitchClosesAndRestartsAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            var accountA = Snapshot("user-a", "account-a", "workspace-a", "a", 1_700_000_000);
            var accountB = Snapshot("user-b", "account-b", "workspace-b", "b", 1_700_000_010);
            SeedProfiles(paths, accountA, ("AccountA", accountA), ("AccountB", accountB));
            var process = new FakeProcessController(running: true);

            using var service = CreateService(paths, process: process);
            var result = await service.SwitchToProfileAsync("AccountB");

            Check(result.Status == SwitchProfileStatus.CodexStillRunning, result.Message);
            Check(process.CloseCalls == 0 && process.RestartCalls == 0 && process.Running, "A blocked switch touched the client.");
            Check((await Read(paths.ActiveAuthPath)).Identity.Matches(accountA.Identity), "A blocked switch changed credentials.");
        });
    }

    private static async Task StrictInvalidationRestoresPreviousAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            var accountA = Snapshot("user-a", "account-a", "workspace-a", "a", 1_700_000_000);
            var accountB = Snapshot("user-b", "account-b", "workspace-b", "b", 1_700_000_010);
            SeedProfiles(paths, accountA, ("AccountA", accountA), ("AccountB", accountB));
            var repository = Repository(paths);
            repository.SaveAppConfig(repository.LoadAppConfig() with { StrictVerification = true });
            var verifier = new FakeAppServerClient(new AuthVerificationResult(
                AuthVerificationStatus.RefreshTokenInvalidated,
                null,
                "refresh_token_invalidated"));

            using var service = CreateService(paths, appServer: verifier);
            var result = await service.SwitchToProfileAsync("AccountB");

            Check(result.Status == SwitchProfileStatus.RequiresReauthentication, "Invalid refresh token was not surfaced.");
            Check((await Read(paths.ActiveAuthPath)).ContentFingerprint == accountA.ContentFingerprint,
                "The outgoing credentials were not restored.");
            Check(repository.LoadAppConfig().ActiveProfile == "AccountA", "ActiveProfile was not rolled back.");
            Check(!File.Exists(paths.TransactionJournalPath), "A completed rollback left a transaction journal.");
        });
    }

    private static async Task UnknownLiveAccountIsProtectedAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            var accountA = Snapshot("user-a", "account-a", "workspace-a", "a", 1_700_000_000);
            var accountB = Snapshot("user-b", "account-b", "workspace-b", "b", 1_700_000_010);
            var unknown = Snapshot("user-c", "account-c", "workspace-c", "c", 1_700_000_020);
            SeedProfiles(paths, unknown, ("AccountA", accountA), ("AccountB", accountB));
            var process = new FakeProcessController(running: true);

            using var service = CreateService(paths, process: process);
            var before = (await Read(paths.ActiveAuthPath)).ContentFingerprint;
            var result = await service.SwitchToProfileAsync("AccountB");

            Check(result.Status == SwitchProfileStatus.Failed, "An unknown live account was allowed to switch.");
            Check(process.CloseCalls == 0, "Codex was closed before the unknown account was protected.");
            Check((await Read(paths.ActiveAuthPath)).ContentFingerprint == before, "Unknown live credentials were overwritten.");
        });
    }

    private static async Task StrictRefreshIsCapturedAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            var accountA = Snapshot("user-a", "account-a", "workspace-a", "a", 1_700_000_000);
            var accountBOld = Snapshot("user-b", "account-b", "workspace-b", "b-old", 1_700_000_010);
            var accountBNew = Snapshot("user-b", "account-b", "workspace-b", "b-new", 1_700_000_020);
            SeedProfiles(paths, accountA, ("AccountA", accountA), ("AccountB", accountBOld));
            var repository = Repository(paths);
            repository.SaveAppConfig(repository.LoadAppConfig() with { StrictVerification = true });
            var verifier = new FakeAppServerClient(
                new AuthVerificationResult(AuthVerificationStatus.Success, "fake@example.test", null),
                onVerify: () => AtomicFile.WriteBytes(paths.ActiveAuthPath, accountBNew.Bytes));

            using var service = CreateService(paths, appServer: verifier);
            var result = await service.SwitchToProfileAsync("AccountB");

            Check(result.Status == SwitchProfileStatus.Success, result.Message);
            Check((await Read(paths.ActiveAuthPath)).ContentFingerprint == accountBNew.ContentFingerprint,
                "The refreshed live generation was not retained.");
            Check((await Read(repository.GetProfileAuthPath("AccountB"))).ContentFingerprint == accountBNew.ContentFingerprint,
                "The refreshed generation was not captured in the target profile.");
        });
    }

    private static async Task UsageRefreshIsCredentialReadOnlyAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            var accountA = Snapshot("user-a", "account-a", "workspace-a", "a", 1_700_000_000);
            SeedProfiles(paths, accountA, ("AccountA", accountA));
            var usage = new FakeUsageClient();
            var profilePath = Repository(paths).GetProfileAuthPath("AccountA");
            var liveBefore = AuthHash.Bytes(await File.ReadAllBytesAsync(paths.ActiveAuthPath));
            var profileBefore = AuthHash.Bytes(await File.ReadAllBytesAsync(profilePath));

            using var service = CreateService(paths, usage: usage);
            await service.RefreshActiveProfileAsync();

            Check(AuthHash.Bytes(await File.ReadAllBytesAsync(paths.ActiveAuthPath)) == liveBefore,
                "Usage refresh modified live credentials.");
            Check(AuthHash.Bytes(await File.ReadAllBytesAsync(profilePath)) == profileBefore,
                "Usage refresh modified stored credentials.");
            Check(Directory.GetFiles(paths.BackupsDir).Length == 0, "Usage refresh created a backup.");
            Check(usage.Calls == 1 && File.Exists(paths.UsageCachePath), "Usage cache was not updated.");
        });
    }

    private static async Task JournalRecoveryAsync()
    {
        await InTemporaryStoreAsync(async paths =>
        {
            var accountA = Snapshot("user-a", "account-a", "workspace-a", "a", 1_700_000_000);
            var accountB = Snapshot("user-b", "account-b", "workspace-b", "b", 1_700_000_010);
            SeedProfiles(paths, accountB, ("AccountA", accountA), ("AccountB", accountB));
            var repository = Repository(paths);
            repository.SaveAppConfig(repository.LoadAppConfig() with { ActiveProfile = "AccountA" });
            repository.WriteJournal(new CredentialTransaction(
                "tx", "switch", "installed", "AccountA", "AccountB",
                accountA.ContentFingerprint, accountB.ContentFingerprint,
                accountB.Identity.Fingerprint, DateTimeOffset.UtcNow.ToString("O"), DateTimeOffset.UtcNow.ToString("O")));

            Check(await repository.RecoverJournalAsync(), "The transaction was not recovered.");
            Check(repository.LoadAppConfig().ActiveProfile == "AccountB", "Journal recovery chose the wrong profile.");
            Check(!File.Exists(paths.TransactionJournalPath), "Recovered journal was not cleared.");
        });
    }

    private static Task UsageWindowsAreClassifiedByDurationAsync()
    {
        var appServerJson = JsonNode.Parse("""
            {
              "rateLimits": {
                "primary": { "usedPercent": 71, "windowDurationMins": 10080, "resetsAt": 200 },
                "secondary": { "usedPercent": 13, "windowDurationMins": 300, "resetsAt": 100 }
              }
            }
            """);
        var appServerUsage = CodexAppServerClient.NormalizeRateLimits(appServerJson);
        Check(appServerUsage.Session.WindowDurationMins == 300 && appServerUsage.Session.UsedPercent == 13,
            "app-server session window was selected by position instead of duration.");
        Check(appServerUsage.Weekly.WindowDurationMins == 10_080 && appServerUsage.Weekly.UsedPercent == 71,
            "app-server weekly window was selected by position instead of duration.");

        var whamJson = JsonNode.Parse("""
            {
              "rate_limit": {
                "primary_window": { "used_percent": 62, "limit_window_seconds": 604800, "reset_at": 200 },
                "secondary_window": { "used_percent": 9, "limit_window_seconds": 18000, "reset_at": 100 }
              }
            }
            """);
        var whamUsage = UsageClient.NormalizeWhamUsage(whamJson);
        Check(whamUsage.Session.WindowDurationMins == 300 && whamUsage.Session.UsedPercent == 9,
            "wham session window was selected by position instead of duration.");
        Check(whamUsage.Weekly.WindowDurationMins == 10_080 && whamUsage.Weekly.UsedPercent == 62,
            "wham weekly window was selected by position instead of duration.");

        var weeklyOnlyJson = JsonNode.Parse("""
            {
              "rateLimits": {
                "primary": { "usedPercent": 44, "windowDurationMins": 10080, "resetsAt": 300 },
                "secondary": null
              }
            }
            """);
        var weeklyOnly = CodexAppServerClient.NormalizeRateLimits(weeklyOnlyJson);
        Check(!weeklyOnly.Session.UsedPercent.HasValue && !weeklyOnly.Session.WindowDurationMins.HasValue,
            "A weekly-only response was duplicated into the five-hour window.");
        Check(weeklyOnly.Weekly.WindowDurationMins == 10_080 && weeklyOnly.Weekly.UsedPercent == 44,
            "The weekly-only response was not retained as weekly.");

        var cachedDuplicate = UsageWindowClassifier.NormalizeCached(new UsageRecord
        {
            Session = new UsageWindow(44, 10_080, 300),
            Weekly = new UsageWindow(44, 10_080, 300),
        });
        Check(!cachedDuplicate.Session.UsedPercent.HasValue && cachedDuplicate.Weekly.UsedPercent == 44,
            "A duplicated weekly window already present in the cache was not repaired.");
        return Task.CompletedTask;
    }

    private static AICountsManagerService CreateService(
        AppPaths paths,
        FakeProcessController? process = null,
        FakeAppServerClient? appServer = null,
        FakeUsageClient? usage = null,
        bool startWatcher = false) =>
        new(paths, process ?? new FakeProcessController(false), appServer ?? new FakeAppServerClient(),
            usage ?? new FakeUsageClient(), startWatcher);

    private static ProfileRepository Repository(AppPaths paths) => new(paths, (_, _) => { });

    private static void SeedProfiles(
        AppPaths paths,
        AuthSnapshot live,
        params (string Name, AuthSnapshot Snapshot)[] profiles)
    {
        paths.EnsureDirectories();
        var repository = Repository(paths);
        foreach (var profile in profiles)
        {
            repository.AddOrUpdateFromSnapshot(profile.Name, profile.Snapshot);
        }
        AtomicFile.WriteBytes(paths.ActiveAuthPath, live.Bytes);
        var active = profiles.FirstOrDefault(item => item.Snapshot.Identity.Matches(live.Identity));
        repository.SaveAppConfig(repository.LoadAppConfig() with
        {
            ActiveProfile = string.IsNullOrWhiteSpace(active.Name) ? null : active.Name,
            LastUpdatedAt = DateTimeOffset.UtcNow.ToString("O"),
        });
    }

    private static AuthSnapshot Snapshot(
        string userId,
        string accountId,
        string workspaceId,
        string generation,
        long issuedAt)
    {
        var claims = new Dictionary<string, object?>
        {
            ["sub"] = userId,
            ["email"] = $"{userId}@example.test",
            ["iat"] = issuedAt,
            ["exp"] = issuedAt + 3_600,
            ["nonce"] = generation,
            ["https://api.openai.com/auth"] = new Dictionary<string, object?>
            {
                ["chatgpt_user_id"] = userId,
                ["chatgpt_account_id"] = accountId,
                ["organizations"] = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["id"] = workspaceId,
                        ["is_default"] = true,
                    },
                },
            },
        };
        var root = new Dictionary<string, object?>
        {
            ["auth_mode"] = "chatgpt",
            ["tokens"] = new Dictionary<string, object?>
            {
                ["id_token"] = Jwt(claims),
                ["access_token"] = Jwt(claims),
                ["refresh_token"] = $"fake-refresh-{userId}-{generation}",
                ["account_id"] = accountId,
            },
            ["last_refresh"] = DateTimeOffset.FromUnixTimeSeconds(issuedAt).ToString("O"),
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(root, new JsonSerializerOptions { WriteIndented = true });
        return AuthSnapshot.Parse(bytes, "fake auth");
    }

    private static string Jwt(object claims)
    {
        static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{Encode(Encoding.UTF8.GetBytes("{\"alg\":\"none\"}"))}.{Encode(JsonSerializer.SerializeToUtf8Bytes(claims))}.signature";
    }

    private static async Task<AuthSnapshot> Read(string path) => await StableAuthFile.ReadAsync(
        path,
        quietPeriod: TimeSpan.FromMilliseconds(5));

    private static async Task EventuallyAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(6);
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                if (await condition())
                {
                    return;
                }
            }
            catch (IOException)
            {
                // The watcher may be between File.Replace and readback.
            }
            await Task.Delay(75);
        }
        throw new TimeoutException("The expected asynchronous state was not reached.");
    }

    private static async Task InTemporaryStoreAsync(Func<AppPaths, Task> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "AICountsManager.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await test(AppPaths.CreateForTesting(root));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch
            {
            }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class FakeProcessController(bool running) : ICodexProcessController
    {
        public bool Running { get; private set; } = running;
        public int CloseCalls { get; private set; }
        public int RestartCalls { get; private set; }
        public int CaptureCalls { get; private set; }

        public CodexRuntimeState CaptureState()
        {
            CaptureCalls++;
            return new(Running, "fake-codex.exe", Running ? [42] : []);
        }

        public Task<bool> CloseNormallyAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            CloseCalls++;
            Running = false;
            return Task.FromResult(true);
        }

        public Task<bool> RestartAsync(string? preferredExecutablePath, TimeSpan timeout, CancellationToken cancellationToken)
        {
            RestartCalls++;
            Running = true;
            return Task.FromResult(true);
        }
    }

    private sealed class FakeAppServerClient(
        AuthVerificationResult? verification = null,
        UsageRecord? usage = null,
        Action? onVerify = null) : ICodexAppServerClient
    {
        public Task<AuthVerificationResult> VerifyAsync(bool forceRefresh, CancellationToken cancellationToken)
        {
            onVerify?.Invoke();
            return Task.FromResult(
                verification ?? new AuthVerificationResult(AuthVerificationStatus.Success, "fake@example.test", null));
        }

        public Task<UsageRecord> ReadRateLimitsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(usage ?? FakeUsageClient.Result());
    }

    private sealed class FakeUsageClient : IUsageClient
    {
        public int Calls { get; private set; }

        public Task<UsageRecord> ReadAsync(AuthSnapshot snapshot, string codexConfigPath, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Result());
        }

        public static UsageRecord Result() => new()
        {
            CheckedAt = DateTimeOffset.UtcNow.ToString("O"),
            Status = "ok",
            Session = new UsageWindow(10, 300, DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()),
            Weekly = new UsageWindow(20, 10_080, DateTimeOffset.UtcNow.AddDays(2).ToUnixTimeSeconds()),
        };
    }
}
