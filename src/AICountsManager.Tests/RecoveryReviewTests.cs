using AICountsManager;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;

namespace AICountsManager.Tests;

internal static partial class Program
{
    private static Task ReviewClaudePreferencesAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        using var fixture = new ClaudeFixtureStore(paths);
        var config = Path.Combine(paths.AppHome, "config", "provider-claude.json");
        const string broken = """{"claude":""";
        AtomicFile.WriteText(config, broken);
        var accounts = new ClaudeAccounts(paths.AppHome, fixture.Archive, fixture.Http, Repository(paths).SanitizeProfileName, () => {}, (_, _) => {});
        using var service = new AICountsManagerService(paths, new FakeProcessController(false), new FakeAppServerClient(),
            new FakeUsageClient(), false, claudeAccounts: accounts);
        var rejected = false;
        try { await service.SetCurrentProviderEnabledAsync(ProviderIds.Claude, true); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected && !accounts.Enabled && File.ReadAllText(config) == broken
            && service.BuildDashboardState().RecoveryWarning?.Contains("provider-claude.json") == true,
            "An activation overwrote Claude preferences that could not be read.");
    });

    private static Task ReviewProviderPreferencesAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        var config = Path.Combine(paths.AppHome, "config", "provider-antigravity.json");
        var broken = new FakeQuotaProvider();
        var other = new FakeQuotaProvider { Id = ProviderIds.Cursor, Result = SampleAntigravity() with { Provider = ProviderIds.Cursor } };
        var directory = Directory.CreateDirectory(Path.Combine(paths.AppHome, "config", "provider-demo.json"));
        Check(!ProviderPreferences.Read(directory.FullName, "demo", true).Enabled, "An invalid settings path enabled a provider.");
        foreach (var value in new[] { "{", "null", "{}", """{"antigravity":"false"}""",
            """{"antigravity":false,"antigravity":true}""", new string('x', 128 * 1024 + 1) })
        {
            AtomicFile.WriteText(config, value);
            using var service = new AICountsManagerService(paths, new FakeProcessController(false), new FakeAppServerClient(),
                new FakeUsageClient(), false, broken, additionalProviders: [other]);
            await service.RefreshCurrentProvidersAsync();
            var state = service.BuildDashboardState();
            Check(!service.AntigravityEnabled && broken.Calls == 0 && File.ReadAllText(config) == value,
                "Unreadable provider preferences silently enabled an adapter.");
            Check(state.RecoveryWarning?.Contains("provider-antigravity.json") == true && service.CodexEnabled
                && service.CurrentProviders.Single(p => p.Id == other.Id).Enabled && other.Calls > 0,
                "A damaged provider preference hid the cause or disabled a different provider.");
            var blocked = false;
            try { await service.SetAntigravityEnabledAsync(true); }
            catch (InvalidOperationException) { blocked = true; }
            Check(blocked && File.ReadAllText(config) == value, "The broken preference file was replaced.");
        }
        AtomicFile.WriteText(config, """{"antigravity":false}""");
        using var repaired = new AICountsManagerService(paths, new FakeProcessController(false), new FakeAppServerClient(),
            new FakeUsageClient(), false, broken);
        Check(!repaired.AntigravityEnabled && repaired.BuildDashboardState().RecoveryWarning is null, "A valid opt-out was overridden.");
        await repaired.SetAntigravityEnabledAsync(true);
        Check(repaired.AntigravityEnabled && broken.Calls == 1, "A repaired provider could not be enabled.");
    });

    private static Task ReviewConfigSwitchesAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        foreach (var value in new[] { """{"CodexEnabled":"false"}""", """{"StrictVerification":0}""",
            """{"CodexEnabled":true,"codex_enabled":false}""", """{"CodexEnabled":null}""" })
        {
            AtomicFile.WriteText(paths.AppConfigPath, value);
            using var service = CreateService(paths);
            await service.InitializeAsync();
            Check(!service.CodexEnabled && service.BuildDashboardState().RecoveryWarning?.Contains("app_config.json") == true
                && File.ReadAllText(paths.AppConfigPath) == value, "Invalid switches re-enabled Codex or removed strict verification.");
        }
        foreach (var value in new[] { """{"codex_enabled":false,"strict_verification":true}""", """{"codexEnabled":false,"strictVerification":true}""" })
        {
            AtomicFile.WriteText(paths.AppConfigPath, value);
            using var service = CreateService(paths);
            await service.InitializeAsync();
            var state = service.BuildDashboardState();
            Check(!service.CodexEnabled && state.StrictVerification && state.RecoveryWarning is null, "A valid switch alias was ignored.");
        }
    });

    private static Task ReviewBrokenStartupAsync(bool pending) => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(async () =>
    {
        paths.EnsureDirectories();
        var file = pending ? Path.Combine(paths.TransactionsDir, "codex-enrollment.json") : paths.AppConfigPath;
        const string broken = """{"CodexEnabled":false,"ActiveProfile":""";
        AtomicFile.WriteText(file, broken);
        using var service = CreateService(paths);
        await service.InitializeAsync();
        Check(!service.CodexEnabled && File.ReadAllText(file) == broken, "Startup overwrote damaged local state or toggled Codex on.");
        var blocked = false;
        try { await service.SetCurrentProviderEnabledAsync(ProviderIds.Codex, true); }
        catch (InvalidOperationException) { blocked = true; }
        Check(blocked && File.ReadAllText(file) == broken, "A setting change discarded the damaged file.");
        using var form = new WidgetForm(service, new UiTheme(true, false, false), false);
        form.ApplyState(service.BuildDashboardState());
        Check(((C.Border)form.Visual.FindName("WarningBanner")).Visibility == W.Visibility.Visible
            && ((C.TextBlock)form.Visual.FindName("WarningText")).Text.Contains(Path.GetFileName(file)),
            "Recovery needs to identify the file in the panel.");
        // The application must be able to start again after a repair.
        if (pending) File.Delete(file); else AtomicFile.WriteText(file, """{"StrictVerification":true,"CodexEnabled":true}""");
        using var restarted = CreateService(paths);
        await restarted.InitializeAsync();
        Check(restarted.CodexEnabled, "Repair and restart did not recover Codex.");
    }));
    private static Task ReviewBrokenConfigAsync() => ReviewBrokenStartupAsync(false);
    private static Task ReviewBrokenEnrollmentAsync() => ReviewBrokenStartupAsync(true);

    private static Task ReviewMainLogLimitAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        File.WriteAllText(paths.LogFilePath, new string('x', 128 * 1024));
        using var service = CreateService(paths);
        await service.InitializeAsync();
        Check(new FileInfo(paths.LogFilePath).Length <= 128 * 1024 && File.Exists(paths.LogFilePath + ".previous"),
            "The main activity log grows indefinitely.");
    });

    private static Task ReviewAccentContrastAsync() => RunOnUiThreadAsync(() =>
    {
        static double Luminance(M.Color c) => .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB;
        static double Ratio(M.Color a, M.Color b)
        {
            var x = Luminance(a); var y = Luminance(b);
            return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
        }
        foreach (var dark in new[] { false, true })
        foreach (var transparent in new[] { false, true })
        foreach (var accent in new[] { M.Colors.White, M.Colors.Black, M.Colors.Yellow, M.Colors.Lime, M.Colors.DodgerBlue })
        {
            var theme = new UiTheme(dark, transparent, false, SystemAccent: accent);
            var card = theme.CardOnPanel;
            var button = UiTheme.Blend(card, theme.Accent, 25 / 255d);
            Check(Ratio(theme.Accent, theme.Surface) >= 4.5 && Ratio(theme.Accent, card) >= 4.5
                && Ratio(theme.Accent, button) >= 4.5 && Ratio(theme.Muted, card) >= 4.5 && Ratio(theme.Text, card) >= 4.5,
                "A text action or a card label lost contrast on the composited Windows tint.");
        }
        return Task.CompletedTask;
    });
}
