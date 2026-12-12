using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using AICountsManager;

namespace AICountsManager.Tests;

internal static partial class Program
{
    private static Task ReviewOrderRoundTripAsync() => InTemporaryStoreAsync(paths =>
    {
        paths.EnsureDirectories();
        var repo = Repository(paths);
        string[] ids = ["claude:" + Guid.NewGuid().ToString("N"), "codex:Trabajo", "provider:cursor", "claude:" + Guid.NewGuid().ToString("N")];
        repo.SaveAppConfig(new AppConfig("Trabajo", null, AccountOrder: [..ids, ids[1], "???", "claude:bad"]));
        Check(Repository(paths).LoadAppConfig().AccountOrder!.SequenceEqual(ids),
            "Reload discarded the saved positions of named Claude accounts.");
        return Task.CompletedTask;
    });

    private static Task ReviewCacheIsolationAsync() => InTemporaryStoreAsync(paths =>
    {
        paths.EnsureDirectories();
        var repo = Repository(paths);
        repo.SaveUsage("Válida", FakeUsageClient.Result());
        var json = JsonNode.Parse(File.ReadAllText(paths.UsageCachePath))!;
        json["Accounts"]!["Dañada"] = JsonNode.Parse("""{"Status":"ok","Session":{"UsedPercent":"??","WindowDurationMins":300}}""");
        File.WriteAllText(paths.UsageCachePath, json.ToJsonString());
        repo.SaveUsage("Nueva", FakeUsageClient.Result());
        var saved = repo.LoadUsageCache();
        Check(saved.Accounts.GetValueOrDefault("Válida")?.Weekly.UsedPercent == 20 && saved.Accounts.ContainsKey("Nueva"),
            "A malformed account erased another account's cached quota on the next save.");
        return Task.CompletedTask;
    });

    private static Task ReviewReadingsAsync() => InTemporaryStoreAsync(async paths =>
    {
        var auth = Snapshot("u", "a", "w", "1", 1700000000);
        SeedProfiles(paths, auth, ("Personal", auth));
        var repo = Repository(paths);
        repo.SaveUsage("Personal", FakeUsageClient.Result() with { CheckedAt = DateTimeOffset.UtcNow.AddMinutes(-38).ToString("O") });
        repo.SaveUsage("Ya eliminada", FakeUsageClient.Result());
        using var service = CreateService(paths);
        var state = service.BuildDashboardState();
        Check(state.UpdatedLabel == state.Profiles.Single().UpdatedLabel, "Orphaned entries changed the footer timestamp.");
        await service.SetCurrentProviderEnabledAsync(ProviderIds.Codex, false);
        Check(service.BuildDashboardState().UpdatedLabel == AICountsManagerService.FormatRelative(null),
            "Disabled accounts still supplied the footer timestamp.");
    });

    private static Task ReviewFreshnessAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var reading = SampleAntigravity();
        Check(!((reading with { CheckedAt = now.AddDays(1).ToString("O") }).Fresh),
            "A future reading was marked up to date.");
        Check(!((reading with { Quotas = [new("week", "", "", 10, 10080, now.AddMinutes(-1).ToUnixTimeSeconds())] }).Fresh),
            "An expired reading was marked up to date.");
        Check(!((reading with { Quotas = [] }).Fresh), "An empty reading was counted as current.");
        Check(new MetricsHistory(new([], false, "invalid", null), DateOnly.FromDateTime(now.LocalDateTime))
            .Read(DateOnly.FromDateTime(now.LocalDateTime), DateOnly.FromDateTime(now.LocalDateTime), DateOnly.FromDateTime(now.LocalDateTime))
            .HasKnownTotal == false, "An invalid history timestamp was presented as zero activity.");
        return Task.CompletedTask;
    }

    private static Task ReviewBoundedHttpAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        var auth = Snapshot("u", "a", "w", "1", 1700000000);
        var handler = new SessionHttp();
        using var http = new HttpClient(handler);
        var client = new UsageClient(http);
        var bigBody = new string(' ', 1024 * 1024 + 1);
        handler.Reply = (r, _) => Task.FromResult(Response(r.RequestUri!.AbsolutePath.EndsWith("/usage")
            ? bigBody + PlanPayload().ToJsonString() : "{}"));
        var result = await client.ReadAsync(auth, paths.CodexConfigPath, default);
        Check(result.Status == "error" && handler.Calls == 1, "Oversized Codex response accepted or queried optional details.");
        handler.Reply = (r, _) => Task.FromResult(Response(r.RequestUri!.AbsolutePath.EndsWith("/usage")
            ? PlanPayload().ToJsonString() : bigBody + "{}"));
        Check((await client.ReadAsync(auth, paths.CodexConfigPath, default)).Status == "ok",
            "An oversized optional reset inventory discarded a valid quota.");
    });

    private static Task ReviewCloudBackoffAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        var handler = new CloudHandler { Reply = _ =>
        {
            var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(8));
            return limited;
        }};
        using var http = new HttpClient(handler);
        var registry = new CurrentProviderRegistry(paths, [new AntigravityCloudProvider(new CloudCredentials(), http)]);
        await registry.RefreshAsync(default);
        Check(registry.Accounts.Single().RetryAfterSeconds == 480, "Antigravity lost the HTTP Retry-After value.");
        await registry.SetEnabledAsync(ProviderIds.Antigravity, true, default);
        await registry.SetEnabledAsync(ProviderIds.Antigravity, false, default);
        await registry.SetEnabledAsync(ProviderIds.Antigravity, true, default);
        Check(handler.Quotas == 1, "Reconnecting a provider bypassed the active 429 pause.");
    });

    private static Task ReviewCloudIdentityAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        var credentials = new CloudCredentials();
        var handler = new CloudHandler();
        using var http = new HttpClient(handler);
        var provider = new AntigravityCloudProvider(credentials, http);
        var first = new CurrentProviderStore(paths, provider);
        await first.RefreshAsync(default);
        Check(first.Snapshot is { Quotas.Count: > 0, Status: "ok" }, "Cloud fixture did not load.");
        handler.Reply = _ => new(HttpStatusCode.ServiceUnavailable);
        var same = new CurrentProviderStore(paths, provider);
        await same.RefreshAsync(default);
        Check(same.Snapshot is { Status: "error", Quotas.Count: > 0 }, "A temporary fault discarded the same account's quota.");
        credentials.Value = credentials.Value! with { Email = "other@example.test", Fingerprint = "two", Name = "B" };
        var next = new CurrentProviderStore(paths, provider);
        await next.RefreshAsync(default);
        Check(next.Snapshot is { Status: "error", Quotas.Count: 0 } && next.Snapshot.Email != "a@example.test",
            "After switching sessions a failed query retained the previous identity and quotas.");
    });

    private static Task ReviewProviderCacheShapeAsync() => InTemporaryStoreAsync(paths =>
    {
        paths.EnsureDirectories();
        using var doc = JsonDocument.Parse("""{"Provider":"claude","Name":"test","Quotas":null}""");
        Check(ProviderUsage.ReadCache(doc.RootElement) is null, "A null quota list can reach account rendering.");
        using var bad = JsonDocument.Parse("""{"Provider":"claude","Name":"test","Quotas":[null]}""");
        Check(ProviderUsage.ReadCache(bad.RootElement) is null, "A malformed quota can reach account rendering.");
        return Task.CompletedTask;
    });
}
