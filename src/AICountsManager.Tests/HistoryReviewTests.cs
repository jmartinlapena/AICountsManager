using AICountsManager;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AICountsManager.Tests;

internal static partial class Program
{
    private static Task ReviewMissingCodexHistoryAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        var cache = Path.Combine(paths.AppHome, "nothing.json");
        var snapshot = await new TokenHistory(paths.CodexHome, cache).RefreshAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var period = new MetricsHistory(snapshot, today).Read(today, today, today);
        Check(!period.HasKnownTotal && period.MissingProviders.Contains(ProviderIds.Codex),
            "An absent history directory was reported as zero tokens.");
        Directory.CreateDirectory(Path.Combine(paths.CodexHome, "sessions"));
        snapshot = await new TokenHistory(paths.CodexHome, cache).RefreshAsync();
        period = new MetricsHistory(snapshot, today).Read(today, today, today);
        Check(period.HasKnownTotal && period.Total == 0, "A successfully scanned empty directory is not a known zero.");
    });

    private static Task ReviewCursorHistoryAsync(string scenario) => InTemporaryStoreAsync(async paths =>
    {
        var source = new SessionFixture { Value = new(CursorJwt("one")) };
        var cache = Path.Combine(paths.AppHome, "cache", "cursor.json");
        var handler = new SessionHttp();
        using var http = new HttpClient(handler);
        object Row(int amount) => new
        {
            id = "synthetic", timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(),
            model = "example", tokenUsage = new { inputTokens = amount, outputTokens = 0 }
        };
        HttpResponseMessage Reply(params object[] events) => Response(JsonSerializer.Serialize(new
        {
            totalUsageEventsCount = events.Length, usageEventsDisplay = events
        }));
        handler.Reply = (_, _) => Task.FromResult(Reply(Row(120)));
        var initial = await new CursorTokenHistory(source, http, cache).RefreshAsync(default);
        Check(initial.Days.Single().Total == 120, "Cursor fixture could not be loaded.");
        var before = File.ReadAllText(cache);
        if (scenario == "cache")
        {
            var json = JsonNode.Parse(before)!;
            json["Days"] = new JsonArray((JsonNode?)null);
            AtomicFile.WriteText(cache, json.ToJsonString());
        }
        handler.Reply = (_, _) =>
        {
            if (scenario == "identity")
            {
                source.Value = new(CursorJwt("two"));
                throw new HttpRequestException("Simulated interruption.");
            }
            return Task.FromResult(scenario switch
            {
                "broken" => Reply(new { id = "broken" }),
                "overlap" => Reply(Row(67), Row(67)),
                "cache" => Reply(Row(137)),
                _ => throw new InvalidOperationException()
            });
        };
        var result = await new CursorTokenHistory(source, http, cache).RefreshAsync(default);
        if (scenario == "cache")
            Check(result.Days.Single().Total == 137 && !result.Partial, "Malformed Cursor day blocked a new complete response.");
        else
        {
            Check(File.ReadAllText(cache) == before, "An inconsistent Cursor response replaced the last complete week.");
            if (scenario == "identity")
                Check(result.Days.Count == 0, "An interrupted request exposed the previous session's Cursor history.");
            else
                Check(result.Partial && result.Days.Single().Total == 120, "Incomplete Cursor data was reported as complete.");
        }
    });
    private static Task ReviewCursorBrokenEventAsync() => ReviewCursorHistoryAsync("broken");
    private static Task ReviewCursorInterruptedIdentityAsync() => ReviewCursorHistoryAsync("identity");
    private static Task ReviewCursorOverlapAsync() => ReviewCursorHistoryAsync("overlap");
    private static Task ReviewCursorNullCacheAsync() => ReviewCursorHistoryAsync("cache");
}
