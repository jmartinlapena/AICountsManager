using AICountsManager;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;

namespace AICountsManager.Tests;

internal static partial class Program
{
    private static Task ReviewCursorQuotaSessionAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        var source = new SessionFixture { Value = new(CursorJwt("one"), "first@example.test") };
        var handler = new SessionHttp { Reply = (_, _) => Task.FromResult(Response(CursorFixture())) };
        using var http = new HttpClient(handler);
        var provider = new CursorQuotaProvider(source, http);
        var original = new CurrentProviderStore(paths, provider);
        original.SetEnabled(true);
        await original.RefreshAsync(default);
        Check(original.Snapshot is { Quotas.Count: > 0, Status: "ok" }, "Cursor fixture could not be cached.");

        var reopened = new CurrentProviderStore(paths, provider);
        handler.Reply = (_, _) =>
        {
            source.Value = new(CursorJwt("two"), "second@example.test");
            var reply = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            reply.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(8));
            return Task.FromResult(reply);
        };
        await reopened.RefreshAsync(default);
        Check(reopened.Snapshot is { Status: "disconnected", Identity: null, Quotas.Count: 0, Email: null,
                HttpStatus: 429, RetryAfterSeconds: 480 },
            "An HTTP error restored the previous Cursor session after the account changed.");
        reopened.SetEnabled(false); reopened.SetEnabled(true);
        await reopened.RefreshAsync(default);
        Check(handler.Calls == 2, "A session change bypassed the provider wait.");

        handler.Reply = (request, _) =>
        {
            if (request.RequestUri!.Host == "api2.cursor.sh") return Task.FromResult(Response("{}"));
            source.Value = null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        };
        var signedOut = await provider.ReadAsync(new CurrentQuotaRequest(), default);
        Check(signedOut is { Status: "disconnected", Identity: null, Quotas.Count: 0 },
            "The secondary Cursor query reported a logged-out identity.");
    });

    private static async Task ReviewClientFollowupAsync()
    {
        foreach (var id in new[] { ProviderIds.Cursor, ProviderIds.Claude })
        {
            var source = new SessionFixture { Value = new(CursorJwt("old")) };
            var handler = new SessionHttp();
            using var http = new HttpClient(handler);
            IQuotaProvider provider = id == ProviderIds.Cursor ? new CursorQuotaProvider(source, http)
                : new ClaudeQuotaProvider(source, http);
            handler.Reply = (_, _) =>
            {
                source.Value = new(CursorJwt("new"));
                return Task.FromResult(id == ProviderIds.Claude ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Response("{}"));
            };
            var read = await provider.ReadAsync(new CurrentQuotaRequest(), default);
            Check(handler.Calls == 1 && read is { Status: "disconnected", Identity: null, Quotas.Count: 0 },
                "A follow-up request was sent using a session that was no longer current: " + id);
        }
    }

    private static Task ReviewCalendarSelectorsAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        using var service = CreateService(paths);
        var today = new DateOnly(2026, 11, 17);
        var theme = new UiTheme(true, true, false, SystemAccent: M.Colors.Black);
        using var form = new WidgetForm(service, theme, false, () => today);
        form.Visual.Topmost = false;
        form.Visual.Left = form.Visual.Top = -20000;
        form.SetHistoryPreview(ReferenceMetricsHistory());
        form.Visual.Show();
        var panel = UiField<ProviderOverview>(form, "_overview");
        panel.Select(UsageView.Calendar);
        static M.Color Colour(M.Brush brush) => ((M.SolidColorBrush)brush).Color;
        static bool Tinted(M.Color color) => color.A > 0 && (color.R != color.B || color.G != color.B);
        foreach (var dark in new[] { true, false })
        foreach (var accent in new[] { M.Colors.Black, M.Colors.Gray, M.Colors.DodgerBlue, M.Colors.Tomato })
        {
            theme = theme with { Dark = dark, SystemAccent = accent };
            form.Visual.Width = accent == M.Colors.Black ? 300 : 382;
            form.SetTheme(theme);
            form.Visual.UpdateLayout();
            var activeDays = MetricButtons(panel).Where(p => p.Key.StartsWith("month-")).Select(p => p.Value).ToArray();
            Check(activeDays.Length > 0 && activeDays.All(day => Tinted(Colour(day.Background))
                && Colour(day.Foreground) != M.Colors.Black && Colour(((C.TextBlock)day.Content).Foreground) == Colour(day.Foreground)),
                "Calendar cells use monochrome fills or default black numerals.");
            UiClick(MetricButton(panel, "month-" + today.DayNumber));
            form.Visual.UpdateLayout();
            var chosen = MetricButton(panel, "month-" + today.DayNumber);
            var mark = (C.Border)chosen.Template.FindName("SelectionMark", chosen);
            Check(mark.IsVisible && Tinted(Colour(mark.Background)), "The selected day used a black default marker.");
            var opener = MetricButton(panel, "picker");
            Check(Descendants(opener).OfType<C.TextBlock>().All(text => Tinted(Colour(text.Foreground))),
                "The month selector lost its theme.");
            var frame = OpenMetricPicker(panel);
            frame.UpdateLayout();
            var popup = panel.ActivePicker!;
            var left = opener.TranslatePoint(new W.Point(popup.HorizontalOffset, 0), form.Visual).X;
            Check(left >= 0 && left + frame.ActualWidth <= form.Visual.ActualWidth && Tinted(Colour(frame.Background))
                && Colour(frame.Background) != theme.Surface && Colour(frame.Background).A == 255,
                "The month popup is clipped, uses an untinted surface or lets underlying text show through.");
            var selected = PickerControl(frame, "date-" + new DateOnly(2026, 11, 1).DayNumber);
            var unselected = PickerControl(frame, "date-" + new DateOnly(2026, 10, 1).DayNumber);
            Check(Tinted(Colour(selected.Background)) && Colour(selected.Background) != Colour(unselected.Background)
                && Colour(((C.TextBlock)selected.Content).Foreground) == Colour(selected.Foreground)
                && C.Primitives.Selector.GetIsSelected(selected) && !C.Primitives.Selector.GetIsSelected(unselected)
                && Descendants(frame).OfType<C.TextBlock>().All(text => Colour(text.Foreground) != M.Colors.Black),
                "The date selector has black defaults or no distinct selected month.");
            UiClick(PickerControl(frame, "previous"));
            Check(PickerControl(frame, "next").IsEnabled && !PickerControl(frame, "previous").IsEnabled,
                "The year arrows lost their valid date range.");
            UiClick(PickerControl(frame, "next"));
            UiClick(PickerControl(frame, "date-" + new DateOnly(2026, 10, 1).DayNumber));
            Check(panel.PeriodStart == new DateOnly(2026, 10, 1) && !panel.PickerOpen, "Selecting a month broke navigation.");
            UiClick(MetricButton(panel, "next"));
        }
        form.SetTheme(theme with { HighContrast = true });
        var contrast = OpenMetricPicker(panel);
        var current = PickerControl(contrast, "date-" + new DateOnly(2026, 11, 1).DayNumber);
        Check(Colour(current.Background) == W.SystemColors.HighlightColor && Colour(current.Foreground) == W.SystemColors.HighlightTextColor,
            "The selected month ignores system high contrast.");
        panel.ClosePicker();
        return Task.CompletedTask;
    }));

    private static Task ReviewTaskbarTintAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        paths.EnsureDirectories();
        using var service = CreateService(paths);
        var taskbar = M.Color.FromRgb(78, 57, 45);
        var theme = new UiTheme(true, true, false, taskbar, M.Color.FromRgb(130, 111, 88));
        using var form = new WidgetForm(service, theme, false);
        form.ApplyState(SampleState());
        form.Visual.Left = form.Visual.Top = -20000; form.Visual.ShowActivated = false; form.Visual.Show();
        M.Color Shell() => ((M.SolidColorBrush)form.Visual.Resources["ShellTint"]).Color;
        Check(theme.AcrylicTint == taskbar && Shell() == (form.AcrylicEnabled ? M.Color.FromArgb(204, 78, 57, 45) : taskbar),
            "The panel no longer uses the 80% taskbar tint.");
        Check(!form.AcrylicEnabled || WindowMaterial.ReadBackdrop(form.Handle) == 1, "The gray DWM material is still under the taskbar tint.");
        form.SetTheme(theme with { Transparency = false });
        Check(!form.AcrylicEnabled && Shell() == taskbar, "The solid panel differs from the solid Windows taskbar.");
        form.SetTheme(theme with { TaskbarColor = null });
        Check(!form.AcrylicEnabled || WindowMaterial.ReadBackdrop(form.Handle) == 3, "The neutral theme lost its DWM material.");
        return Task.CompletedTask;
    }));

    private static Task ReviewEnergySaverAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(async () =>
    {
        paths.EnsureDirectories();
        using var service = CreateService(paths);
        using var form = new WidgetForm(service, startClock: false);
        form.ApplyState(SampleState());
        form.Visual.Left = form.Visual.Top = -20000; form.Visual.ShowActivated = false; form.Visual.Show();
        async Task Send(Guid setting, int value)
        {
            var data = System.Runtime.InteropServices.Marshal.AllocHGlobal(24);
            try
            {
                System.Runtime.InteropServices.Marshal.StructureToPtr(setting, data, false);
                System.Runtime.InteropServices.Marshal.WriteInt32(data, 16, 4); System.Runtime.InteropServices.Marshal.WriteInt32(data, 20, value);
                SendPowerMessage(form.Handle, EnergySaver.PowerBroadcast, EnergySaver.SettingChange, data);
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(data); }
            await Task.Delay(60);
        }
        try
        {
            await Task.Delay(60);
            await Send(EnergySaver.BatterySaver, 0); await Send(EnergySaver.Energy, 0);
            var normal = form.AcrylicEnabled;
            foreach (var setting in new[] { EnergySaver.BatterySaver, EnergySaver.Energy })
            {
                await Send(setting, 1);
                Check(EnergySaver.IsOn && !UiTheme.Read().Transparency && !form.AcrylicEnabled
                    && ((M.SolidColorBrush)form.Visual.Resources["ShellTint"]).Color.A == 255, "Energy saver left the panel translucent.");
                await Send(setting, 0);
                Check(!EnergySaver.IsOn && form.AcrylicEnabled == normal, "The panel did not recover its transparency after energy saver.");
            }
            await Send(Guid.NewGuid(), 1);
            Check(!EnergySaver.IsOn, "An unrelated power setting changed the panel.");
        }
        finally { using var current = new EnergySaver(form.Handle); await Task.Delay(60); }
    }));
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendPowerMessage(IntPtr window, int message, IntPtr setting, IntPtr data);

    private static Task ReviewPanelMaterialAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        paths.EnsureDirectories();
        using var service = CreateService(paths);
        using var form = new WidgetForm(service, new UiTheme(true, true, false), false);
        var window = form.Visual;
        form.ApplyState(SampleState() with
        {
            OtherAccounts = [SampleAntigravity() with { IsActive = true }],
            AccountOrder = ["codex:Personal", "codex:Trabajo", "codex:Empresa", "provider:antigravity"]
        });
        form.SetHistoryPreview(SampleHistory());
        window.Left = window.Top = -20000;
        window.ShowActivated = false;
        window.Show();
        var overview = (ProviderOverview)((C.StackPanel)window.FindName("DashboardStack")).Children[0];
        var settings = (C.Border)window.FindName("StorageSection");
        var cards = ((C.StackPanel)window.FindName("AccountList")).Children.OfType<C.Border>().ToArray();
        foreach (var dark in new[] { true, false })
        {
            var blue = new UiTheme(dark, true, false, SystemAccent: M.Colors.DodgerBlue);
            var red = blue with { SystemAccent = M.Colors.Tomato };
            var surface = dark ? M.Color.FromRgb(29, 30, 32) : M.Color.FromRgb(240, 242, 244);
            Check(blue.Surface == surface && blue.AcrylicTint == UiTheme.Blend(surface, M.Colors.DodgerBlue, dark ? .46 : .26)
                && blue.CardOnPanel.B > red.CardOnPanel.B && red.CardOnPanel.R > blue.CardOnPanel.R,
                "The shell lost its original palette or the cards no longer inherit the Windows tint.");
            foreach (var theme in new[] { blue, red, red with { Transparency = false }, blue with { HighContrast = true } })
            {
                form.SetTheme(theme);
                window.UpdateLayout();
                var shell = ((M.SolidColorBrush)window.Resources["ShellTint"]).Color;
                var tint = theme.AcrylicTint;
                Check(shell == (form.AcrylicEnabled ? M.Color.FromArgb(166, tint.R, tint.G, tint.B) : theme.Base),
                    "The panel tint or opaque fallback changed.");
                M.Color Fill(byte alpha) => theme.HighContrast ? W.SystemColors.WindowColor
                    : dark ? M.Color.FromArgb(alpha, 255, 255, 255) : M.Color.FromArgb(alpha, 0, 0, 0);
                bool HasFill(C.Border card, byte alpha) => card.Opacity == 1
                    && card.Background is M.SolidColorBrush brush && brush.Color == Fill(alpha);
                Check(HasFill(overview, dark ? (byte)12 : (byte)10) && HasFill(settings, 10),
                    "The summary or settings no longer use the original translucent fill.");
                Check(cards.Length == 4 && HasFill(cards[0], 17) && HasFill(cards[1], 10)
                    && HasFill(cards[2], 10) && HasFill(cards[3], 17),
                    "An account card lost its active or inactive fill, or its contents became translucent.");
            }
        }
        return Task.CompletedTask;
    }));

    private static Task ReviewAllAccountsAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        paths.EnsureDirectories();
        using var service = CreateService(paths);
        using var form = new WidgetForm(service, new UiTheme(true, false, false), false);
        var original = SampleState();
        var now = DateTimeOffset.UtcNow;
        var external = SampleAntigravity() with { Name = "Actual", Identity = "fixture",
            CheckedAt = now.AddMinutes(-4).ToString("O"), Quotas = [new("week", "", "Semanal", 20, 10080, now.AddDays(2).ToUnixTimeSeconds())] };
        var inactive = external with { Provider = ProviderIds.Claude, Name = "Guardada", ProfileId = "saved", IsActive = false,
            CheckedAt = now.AddMinutes(-3).ToString("O"), Quotas = [new("week", "", "Semanal", 10, 10080, now.AddMinutes(2).ToUnixTimeSeconds())] };
        var state = original with { OtherAccounts = [external, inactive],
            AccountOrder = ["codex:Trabajo", "provider:antigravity", "codex:Personal", "claude:saved", "codex:Empresa"] };
        form.ApplyState(state);
        form.SetHistoryPreview(SampleHistory());
        var window = form.Visual;
        window.Left = window.Top = -20000;
        window.ShowActivated = false;
        window.Show();
        var list = (C.StackPanel)window.FindName("AccountList");
        var cards = list.Children.Cast<W.UIElement>().ToArray();
        Check(window.FindName("AccountsHeader") is null && window.FindName("CountLabel") is null,
            "The account list still has a redundant heading or count.");
        var summary = (C.TextBlock)window.FindName("FooterLabel");
        window.UpdateLayout();
        Check(cards.Length == 5 && cards.All(c => c.IsVisible),
            "An unnecessary control is still present or a saved account is hidden.");
        Check(summary.Text.Contains("5/5") && ((C.TextBlock)window.FindName("FooterReset")).Text.Contains("Guardada"),
            "The footer ignored an inactive account.");
        form.ShowSettings(true);
        Check(((C.StackPanel)window.FindName("OrderList")).Children.Count == 5, "Settings lost a saved account.");
        form.ShowSettings(false);
        form.ApplyState(state);
        Check(list.Children.Cast<W.UIElement>().SequenceEqual(cards), "Refreshing changed account order or recreated rows.");
        form.ApplyState(original with { Profiles = original.Profiles.Select(p => p with { IsActive = false }).ToArray() });
        Check(summary.Text.Contains("3/3") && list.Children.Count == 3 && list.Children.Cast<W.UIElement>().All(c => c.IsVisible),
            "The list disappeared when there were no active profiles.");
        return Task.CompletedTask;
    }));

    private static Task ReviewPanelClockAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        paths.EnsureDirectories();
        using var service = CreateService(paths);
        using var form = new WidgetForm(service, new UiTheme(false, false, false), false);
        var at = new DateTimeOffset(2031, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var reset = at.AddHours(3).ToUnixTimeSeconds();
        var sample = SampleProfile("Trabajo", true) with
        {
            SessionWindow = new(25, 300, reset), WeeklyWindow = new(10, 10080, at.AddDays(3).ToUnixTimeSeconds()),
            SessionLimitNotApplicable = false, CheckedAt = at.ToString("O")
        };
        var external = SampleAntigravity() with
        {
            Name = "Actual", Identity = "fixture", Status = "ok", CheckedAt = at.ToString("O"),
            Quotas = [new("short", "", "Sesión", 25, 300, reset)]
        };
        var state = SampleState() with { Profiles = [sample], OtherAccounts = [external] };
        var footer = (C.TextBlock)form.Visual.FindName("FooterReset");
        var summary = (C.TextBlock)form.Visual.FindName("FooterLabel");
        form.ApplyState(state, at);
        var meter = form.Rows.Single().Meters[0];
        Check(meter.Reset.Text == "Reinicio en 3h 0m" && footer.Text.StartsWith("3h 0m · ") && summary.Text.Contains("2/2"),
            "The panel does not use a single reference instant.");
        form.SetTheme(new UiTheme(true, false, false));
        Check(meter.Reset.Text == "Reinicio en 3h 0m", "A theme redraw changed a countdown without updating the footer.");
        form.ApplyState(state, at.AddSeconds(1));
        Check(meter.Reset.Text == "Reinicio en 2h 59m" && footer.Text.StartsWith("2h 59m · "),
            "The row and footer did not update together at a minute boundary.");
        form.ApplyState(state with { Profiles = [] }, at.AddHours(3));
        Check(footer.Text == "—" && summary.Text.Contains("0/1"), "An expired provider remained fresh.");
        form.ApplyState(state with { Profiles = [sample with { SessionLimitNotApplicable = true }], OtherAccounts = [] }, at);
        Check(footer.Text.StartsWith("3d 0h · "), "A hidden session determined the next reset.");
        return Task.CompletedTask;
    }));

    private static Task ReviewSharedMetersAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        paths.EnsureDirectories();
        using var service = CreateService(paths);
        using var form = new WidgetForm(service, new UiTheme(false, false, false), false);
        var window = form.Visual;
        var now = DateTimeOffset.UtcNow;
        var sample = SampleProfile("Trabajo", true) with { CheckedAt = now.ToString("O") };
        var other = SampleAntigravity() with { Quotas = [new("week", "Antigravity", "Semanal", 18, 10080, sample.WeeklyWindow!.ResetsAt)] };
        var state = SampleState() with { Profiles = [sample], OtherAccounts = [other] };
        form.ApplyState(state);
        window.Left = window.Top = -20000;
        window.ShowActivated = false;
        window.Show();
        window.UpdateLayout();
        var list = (C.StackPanel)window.FindName("AccountList");
        static IEnumerable<QuotaMeter> FindMeters(W.DependencyObject parent)
        {
            if (parent is QuotaMeter meter) { yield return meter; yield break; }
            for (var index = 0; index < M.VisualTreeHelper.GetChildrenCount(parent); index++)
                foreach (var item in FindMeters(M.VisualTreeHelper.GetChild(parent, index))) yield return item;
        }
        var original = FindMeters(list).ToArray();
        Check(original.Length == 3 && original[2].Percent.Text == original[1].Percent.Text
            && original[2].Forecast.Text == original[1].Forecast.Text, "Provider-specific meter data drifted.");
        foreach (var meter in original.Skip(1))
        {
            var percent = meter.Percent.TranslatePoint(new(), meter);
            var reset = meter.Reset.TranslatePoint(new(), meter);
            var forecast = meter.Forecast.TranslatePoint(new(), meter);
            Check(percent.X < reset.X && Math.Abs(percent.Y - reset.Y) < 3 && forecast.Y < reset.Y && forecast.X > percent.X,
                "Percent, forecast and reset no longer follow the same layout.");
        }
        form.ApplyState(state with { OtherAccounts = [other with { Status = "stale" }] });
        Check(FindMeters(list).SequenceEqual(original) && !original.Last().Forecast.IsVisible && !original.Last().Marker.IsVisible,
            "An update recreated the meters or retained a stale forecast.");
        form.ApplyState(state with { Profiles = [], OtherAccounts = [] });
        var overview = (ProviderOverview)((C.StackPanel)window.FindName("DashboardStack")).Children[0];
        Check(!overview.IsVisible && !((C.Grid)window.FindName("Footer")).IsVisible, "Empty state presents duplicate data.");
        form.SetHistoryPreview(SampleHistory());
        Check(overview.IsVisible, "Empty state hid known history.");
        return Task.CompletedTask;
    }));

    private static Task ReviewClaudePendingNameAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        using var fixture = new ClaudeFixtureStore(paths);
        fixture.Login(DesktopAccount);
        using var accounts = new ClaudeAccounts(paths.AppHome, fixture.Archive, fixture.Http, Repository(paths).SanitizeProfileName, () => { }, (_, _) => { });
        await accounts.SetEnabledAsync(true);
        await accounts.BeginAsync("Personal");
        var previous = accounts.State.Accounts.Single();
        var rejected = false;
        try { await accounts.RenameAsync(previous.Id, "PERSONAL"); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected && accounts.State.Accounts.Single().Name == previous.Name && accounts.PendingName == "Personal",
            "A rename stole the name reserved for an unfinished Claude enrollment.");
    });

    private static Task ReviewClaudeDeletionAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        using var fixture = new ClaudeFixtureStore(paths);
        var account = new ClaudeAccount(Guid.NewGuid().ToString("N"), "Anterior", DesktopAccount, DesktopOrg, null, null);
        var root = Path.Combine(paths.AppHome, "provider-accounts", "claude");
        var cache = Path.Combine(paths.AppHome, "cache", "claude-accounts.json");
        AtomicFile.WriteText(Path.Combine(root, "accounts.json"), JsonSerializer.Serialize(new ClaudeAccountState([account], account.Id)));
        var reading = SampleAntigravity() with { Provider = ProviderIds.Claude, Name = account.Name, Identity = account.Identity };
        AtomicFile.WriteText(cache, JsonSerializer.Serialize(new Dictionary<string, ProviderUsage> { [account.Id] = reading }));
        using var accounts = new ClaudeAccounts(paths.AppHome, fixture.Archive, fixture.Http, Repository(paths).SanitizeProfileName, () => { }, (_, _) => { });
        await accounts.SetEnabledAsync(true);
        await accounts.DeleteAsync(account.Id);
        Check(!File.ReadAllText(cache).Contains(account.Id) && accounts.State.ActiveId is null && accounts.State.Accounts.Count == 0,
            "Deleting a signed-out Claude profile retained its quota cache or active id.");
    });

    private static async Task ReviewClaudeOptionalProfileAsync()
    {
        var source = new SessionFixture();
        var handler = new SessionHttp();
        using var http = new HttpClient(handler);
        var provider = new ClaudeQuotaProvider(source, http);
        handler.Reply = (request, _) => Task.FromResult(Response(request.RequestUri!.AbsolutePath.EndsWith("profile")
            ? new string(' ', 1024 * 1024 + 1) + "{}" : ClaudeFixture()));
        var quota = await provider.ReadAsync(new CurrentQuotaRequest(), default);
        Check(quota is { Status: "ok", Quotas.Count: > 0 }, "Oversized optional Claude data discarded valid usage.");
        source.Value = source.Value! with { AccountId = DesktopAccount, OrganizationId = DesktopOrg };
        var unverified = await provider.ReadAsync(new CurrentQuotaRequest(), default);
        Check(unverified.Status != "ok" && unverified.Quotas.Count == 0, "A named profile accepted unverified usage.");
    }

    private static Task ReviewClaudeProfileThrottleAsync() => InTemporaryStoreAsync(async paths =>
    {
        paths.EnsureDirectories();
        var source = new SessionFixture();
        var handler = new SessionHttp { Reply = (request, _) =>
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith("profile")) return Task.FromResult(Response(ClaudeFixture()));
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(8));
            return Task.FromResult(response);
        }};
        using var http = new HttpClient(handler);
        var registry = new CurrentProviderRegistry(paths, [new ClaudeQuotaProvider(source, http)]);
        await registry.SetEnabledAsync(ProviderIds.Claude, true, default);
        Check(registry.Accounts.Single() is { Quotas.Count: > 0, HttpStatus: 429, RetryAfterSeconds: 480 },
            "A secondary Claude response lost its Retry-After or discarded valid usage.");
        await registry.SetEnabledAsync(ProviderIds.Claude, false, default);
        await registry.SetEnabledAsync(ProviderIds.Claude, true, default);
        Check(handler.Calls == 2, "A secondary 429 did not stop follow-up requests.");
    });
}
