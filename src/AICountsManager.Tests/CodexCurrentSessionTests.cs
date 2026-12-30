using AICountsManager;

namespace AICountsManager.Tests;

internal static partial class Program
{
    private static Task CodexCurrentSessionAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(async () =>
    {
        var a = Snapshot("a", "a", "w", "1", 1700000000);
        paths.EnsureDirectories(); AtomicFile.WriteBytes(paths.ActiveAuthPath, a.Bytes);
        Check(ProviderIds.SessionName(ProviderIds.Codex, "Ana Pérez") == "Ana" && ProviderIds.SessionName(ProviderIds.Claude, "Ana") == "Ana"
            && ProviderIds.SessionName(ProviderIds.Codex, " ") == "Codex" && ProviderIds.SessionName(ProviderIds.Claude, null) == "Claude"
            && ProviderIds.AccountTitle(ProviderIds.Codex, "Ana") == "Codex · Ana" && ProviderIds.AccountTitle(ProviderIds.Claude, "Claude") == "Claude",
            "Codex and Claude do not name accounts the same way.");
        var usage = new FakeUsageClient();
        using var service = new AICountsManagerService(paths, new FakeProcessController(false), new NoPollingAppServer(), usage, false,
            new FakeQuotaProvider(), additionalProviders: []);
        ProviderUsage? Card() => service.BuildDashboardState().OtherAccounts!.SingleOrDefault(x => x.Provider == ProviderIds.Codex);
        await service.InitializeAsync();
        Check(Card() is { ProfileId: null, IsCurrentSession: true } && service.BuildDashboardState().Profiles.Count == 0, "The open Codex login was not shown, or was saved without asking.");
        await service.RefreshActiveProfileAsync();
        Check(Card() is { Status: "ok", Quotas.Count: 2 } && usage.Calls == 1, "The current login quota was not read.");
        await service.RefreshAllUsageAsync();
        Check(Repository(paths).ListProfiles().Count == 0 && File.ReadAllBytes(paths.ActiveAuthPath).AsSpan().SequenceEqual(a.Bytes), "Showing the current login modified accounts or credentials.");
        Check(service.BuildTrayTooltip(service.BuildDashboardState()).Contains("Codex"), "The tray omitted the current login.");
        using (var widget = new WidgetForm(service, startClock: false))
        {
            widget.ApplyState(service.BuildDashboardState());
            await service.SetAccountOrderAsync(service.BuildDashboardState().OrderedAccounts.Select(x => x.Id).Reverse().ToArray());
            widget.ApplyState(service.BuildDashboardState());
            await service.BeginCodexAccountAsync("Segunda");
            widget.ApplyState(service.BuildDashboardState());
        }
        Check(Card() is null && service.PendingCodexName == "Segunda" && Repository(paths).ListProfiles().Single().Name == "Codex anterior", "Adding an account did not preserve the current login.");
        await service.CancelCodexAccountAsync();
        Check(Card() is null && service.BuildDashboardState().Profiles.Count == 1 && File.Exists(paths.ActiveAuthPath), "Cancelling did not restore the saved login.");
    }));

    private static Task CodexSessionStatesAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        using var service = new AICountsManagerService(paths, new FakeProcessController(false), new NoPollingAppServer(), new FakeUsageClient(), false,
            new FakeQuotaProvider(), additionalProviders: []);
        ProviderUsage? Card() => service.BuildDashboardState().OtherAccounts!.SingleOrDefault(x => x.Provider == ProviderIds.Codex);
        await service.InitializeAsync();
        Check(Card() is null, "A card appeared on a computer that never used Codex.");
        service.EnsureFileModeConfig();
        Check(Card() is { Status: "disconnected" }, "A missing Codex session was not explained.");
        AtomicFile.WriteBytes(paths.ActiveAuthPath, Snapshot("a", "a", "w", "1", 1700000000).Bytes);
        await service.RefreshActiveProfileAsync();
        Check(Card() is { IsCurrentSession: true, Status: "ok" }, "A later login was not picked up by refresh.");
        await service.SetCurrentProviderEnabledAsync(ProviderIds.Codex, false);
        Check(Card() is null, "A disabled Codex still showed its login.");
    });
}
