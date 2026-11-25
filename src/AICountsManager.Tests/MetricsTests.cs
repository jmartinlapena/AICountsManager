using AICountsManager;
using System.Diagnostics;
using System.Globalization;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using W = System.Windows;

namespace AICountsManager.Tests;

internal static partial class Program
{
    private static C.Button MetricButton(ProviderOverview panel, string id) => MetricButtons(panel)[id];
    private static Dictionary<string, C.Button> MetricButtons(ProviderOverview panel) => UiField<Dictionary<string, C.Button>>(panel, "_buttons");
    private static string[] MetricText(ProviderOverview panel) => Descendants(panel).OfType<C.TextBlock>().Select(t => t.Text).ToArray();
    private static C.Border OpenMetricPicker(ProviderOverview panel)
    {
        UiClick(MetricButton(panel, "picker"));
        Check(panel.PickerOpen, "The period caption did not open its date selector.");
        return (C.Border)UiField<C.Primitives.Popup>(panel, "_picker").Child;
    }
    private static C.Button PickerControl(C.Border frame, string id) =>
        Descendants(frame).OfType<C.Button>().Single(button => Equals(button.Tag, "picker-" + id));
    private static IEnumerable<W.DependencyObject> Descendants(W.DependencyObject root)
    {
        foreach (var child in W.LogicalTreeHelper.GetChildren(root).OfType<W.DependencyObject>())
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static Task HistoryDaySelectionAsync() => RunOnUiThreadAsync(() =>
    {
        var theme = new UiTheme(true, false, false);
        var today = new DateOnly(2026, 11, 17);
        var panel = new ProviderOverview(theme, () => today);
        var data = ReferenceMetricsHistory();
        panel.Update(data);
        Check(panel.SelectedView == UsageView.Today && panel.DisplayedPeriod.Total == 146_800 && MetricText(panel).Contains("146.800")
            && !MetricButtons(panel).ContainsKey("previous"), "Today showed a navigable period or an incorrect total.");
        UiClick(MetricButton(panel, "provider-claude"));
        Check(MetricText(panel).Contains("Claude Sonnet") && MetricText(panel).Contains("42.400") && !MetricText(panel).Contains("Gemini Pro"),
            "Provider toggle showed the wrong models or totals.");

        panel.Select(UsageView.Week);
        var week = panel.PeriodStart;
        var weeklyTotal = panel.DisplayedPeriod.Total;
        var thisDay = "week-" + today.DayNumber;
        var weekCell = MetricButton(panel, thisDay);
        var available = new W.Size(350, double.PositiveInfinity);
        panel.Measure(available);
        var unselectedHeight = panel.DesiredSize.Height;
        UiClick(weekCell);
        panel.Measure(available);
        Check(ReferenceEquals(weekCell, MetricButton(panel, thisDay)) && panel.DesiredSize.Height == unselectedHeight,
            "Selecting a day rebuilt or moved the weekly chart.");
        Check(panel.SelectedDay == today && panel.DisplayedPeriod.Total == weeklyTotal
            && MetricText(panel).Contains("146.800 tokens"), "A week day selection replaced the week total or lost the exact number.");
        Check(!MetricButton(panel, "week-" + today.AddDays(1).DayNumber).IsEnabled, "A future day can be selected.");
        UiClick(MetricButton(panel, "week-models"));
        Check(MetricText(panel).Contains("Claude Sonnet") && MetricText(panel).Contains("GPT")
            && MetricText(panel).Contains("42.400"), "Weekly model details lost the selected day or provider.");
        UiClick(MetricButton(panel, "week-models"));
        Check(!MetricText(panel).Contains("Claude Sonnet"), "Weekly model disclosure cannot be closed.");
        var focusBorder = MetricButton(panel, thisDay).BorderBrush;
        Check(focusBorder is M.SolidColorBrush b && b.Color.A > 0, "Selected week column has no visual outline.");
        UiClick(weekCell);
        Check(panel.SelectedDay is null && !MetricText(panel).Contains("146.800 tokens"), "Clicking again did not clear the daily detail.");
        panel.Select(UsageView.Quotas);
        Check(panel.PeriodStart == week && panel.DisplayedPeriod.Total == weeklyTotal, "Week and Quotas diverged on the current week.");

        UiClick(MetricButton(panel, "previous"));
        Check(panel.DisplayedPeriod.Total == 980_800 && panel.PeriodStart == new DateOnly(2026, 11, 9), "The previous week was not shared.");
        panel.Select(UsageView.Week);
        var wed = new DateOnly(2026, 11, 11);
        UiClick(MetricButton(panel, "week-" + wed.DayNumber));
        Check(MetricText(panel).Contains("980.800") && MetricText(panel).Contains("240.600 tokens"), "The exact day replaced the weekly summary.");
        panel.Update(data with { });
        panel.SetTheme(theme with { Dark = false });
        panel.Select(UsageView.Quotas);
        Check(panel.DisplayedPeriod.Total == 980_800 && MetricText(panel).Contains("981") && MetricText(panel).Contains("mil"), "The ring lost the selected week or its compact units.");
        panel.Select(UsageView.Week);
        Check(panel.SelectedDay == wed, "Weekly date selection was not restored.");
        UiClick(MetricButton(panel, "current"));
        Check(panel.PeriodStart == week && panel.SelectedDay is null, "This week did not clear an unrelated selection.");

        panel.Select(UsageView.Calendar);
        Check(panel.DisplayedPeriod.Total == 1_765_700 && !MetricButtons(panel).ContainsKey("ranking")
            && !MetricText(panel).Any(text => text.Contains("con actividad") || text.Contains("mayor uso")),
            "Calendar lost the total or restored the removed summaries.");
        Check(!MetricButtons(panel).ContainsKey("month-" + today.AddDays(1).DayNumber), "A future calendar date can be selected.");
        UiClick(MetricButton(panel, "month-" + today.DayNumber));
        Check(panel.SelectedDay == today && panel.DisplayedPeriod.Total == 1_765_700 && MetricText(panel).Contains("146.800 tokens")
            && MetricText(panel).Contains("70.600") && MetricText(panel).Contains("24.800"), "Calendar day detail did not preserve the month and match Today.");
        UiClick(MetricButton(panel, "month-" + today.AddDays(-1).DayNumber));
        Check(panel.SelectedDay == today.AddDays(-1) && !MetricText(panel).Contains("146.800 tokens"), "The previous day is still selected.");
        UiClick(MetricButton(panel, "month-" + today.AddDays(-1).DayNumber));
        Check(panel.SelectedDay is null, "Clicking the selected calendar day did not close it.");
        panel.Select(UsageView.Today);
        today = today.AddDays(1);
        panel.RenderPending();
        Check(panel.DisplayedPeriod.Days.Single().Date == today, "Today did not follow the local day.");
        return Task.CompletedTask;
    });

    private static Task MetricsCompactAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(async () =>
    {
        // November 2026 spans six calendar rows. Compare all tabs on the same single-provider account.
        var today = new DateOnly(2026, 11, 17);
        using var service = CreateService(paths);
        using var form = new WidgetForm(service, new UiTheme(true, false, false), false, () => today);
        form.ShowNearTray();
        await EventuallyAsync(() => Task.FromResult(!UiField<bool>(form, "_historyReading")));
        var profile = SampleProfile("Personal", true) with { Resets = InventoryFixture(1) };
        form.ApplyState(SampleState() with { Profiles = [profile], ActiveProfile = profile, OtherAccounts = [] });
        var panel = UiField<ProviderOverview>(form, "_overview");
        var snapshot = MetricsSnapshot(today, [(today, "gpt", 656_234_567L), (today.AddDays(-10), "gpt", 44_000_000L),
            (today.AddMonths(-1), "gpt", 24_000_000L), (today.AddMonths(-2), "gpt", 2_000_000L)]);
        panel.Update(snapshot);
        double Height()
        {
            form.Visual.UpdateLayout();
            form.Visual.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            return panel.ActualHeight;
        }
        var target = Height();
        var windowHeight = form.Visual.ActualHeight;
        var toggle = "provider-" + ProviderIds.Codex;
        Check(MetricText(panel).Contains("gpt"), "The sole provider has no initial models.");
        UiClick(MetricButton(panel, toggle));
        var folded = Height();
        Console.WriteLine($"Single provider expanded={target}, folded={folded}, window={windowHeight}/{form.Visual.ActualHeight} DIP");
        Check(folded <= target - 15 && form.Visual.ActualHeight < windowHeight, "Closing the only provider left unused card or window space.");
        panel.Update(snapshot with { });
        Check(!MetricText(panel).Contains("gpt"), "Refresh reopened the sole provider's models.");
        foreach (var view in new[] { UsageView.Week, UsageView.Quotas, UsageView.Calendar })
        {
            panel.Select(view);
            var height = Height();
            Console.WriteLine($"Compact card {view}={height} DIP, Today={target} DIP");
            Check(height <= target + 38 && height <= 210, $"The {view} card differs from Today by {height - target} DIP.");
        }
        panel.Select(UsageView.Quotas);
        Check(MetricText(panel).Contains("656") && MetricText(panel).Contains("millones")
            && Descendants(panel).OfType<C.Grid>().Any(g => W.Automation.AutomationProperties.GetName(g) == "656.234.567 tokens"),
            "Large ring totals should fit and retain an exact accessible value.");
        panel.Select(UsageView.Week);
        Check(MetricText(panel).Contains("656.234.567") && MetricText(panel).Contains("tokens"), "The weekly headline lost the exact total or inline unit.");
        panel.Select(UsageView.Today);
        UiClick(MetricButton(panel, toggle));
        Check(MetricText(panel).Contains("gpt"), "The sole provider cannot be reopened.");
        var inventoryView = UiField<AvailableResetsView>(form.Rows.Single(), "_resets");
        var reset = UiField<C.Button>(inventoryView, "_toggle");
        reset.Focus();
        Height();
        var plate = (C.Border)reset.Template.FindName("Plate", reset);
        Check(reset.FocusVisualStyle is not null && plate.BorderThickness == new W.Thickness(0) &&
            reset.ActualWidth < inventoryView.ActualWidth - 10 && reset.ActualHeight <= 21,
            "The reset disclosure stretches across the card or its focus border crowds the text.");
        var beforeResets = form.Visual.ActualHeight;
        UiClick(reset);
        Height();
        Check(form.Visual.ActualHeight > beforeResets, "The window did not fit expanded resets.");
        UiClick(reset);
        Height();
        Check(Math.Abs(form.Visual.ActualHeight - beforeResets) <= 1, "Collapsing resets left unused window space.");
        form.ShowSettings(true);
        Height();
        Check(Math.Abs(form.Visual.ActualHeight - beforeResets) <= 1, "Opening settings moved the fitted tray window.");
    }));

    private static Task MetricsHeatAsync()
    {
        var today = new DateOnly(2026, 11, 17);
        var current = MetricsSnapshot(today, [(today, "gpt", 8_000_000L), (today.AddDays(-1), "gpt", 4_000_000L),
            (today.AddDays(-30), "gpt", 1_000_000L), (today.AddDays(-31), "gpt", 3_000_000L),
            (today.AddDays(1), "future", 9_999_999_999L), (MetricsPeriods.Cutoff(today).AddDays(-1), "old", 1L)]);
        var other = MetricsSnapshot(today, [(today.AddDays(-30), "claude", 1_000_000L)]);
        var history = new MetricsHistory(ProviderHistory.Merge(new Dictionary<string, TokenHistorySnapshot>
            { [ProviderIds.Codex] = current, [ProviderIds.Claude] = other }), today);
        int[] levels = [history.Heat(0), history.Heat(2_000_000), history.Heat(3_000_000), history.Heat(4_000_000), history.Heat(6_000_000), history.Heat(8_000_000)];
        Check(levels.SequenceEqual([0, 1, 2, 3, 4, 5]), "Million-token days saturated the calendar or used per-provider/per-month thresholds.");
        var tied = new MetricsHistory(MetricsSnapshot(today, [(today, "m", 500L), (today.AddDays(-1), "m", 500L)]), today);
        Check(tied.Heat(500) == 2 && tied.Heat(0) == 0, "Identical positive days should have one neutral intensity.");
        return Task.CompletedTask;
    }

    private static Task MetricsCoverageAsync() => RunOnUiThreadAsync(() =>
    {
        var today = new DateOnly(2027, 1, 5);
        var cutoff = MetricsPeriods.Cutoff(today);
        var cursorDay = new DateOnly(2027, 1, 4);
        var known = MetricsSnapshot(today, [(new DateOnly(2026, 12, 31), "gpt", 40L), (new DateOnly(2027, 1, 1), "gpt", 50L),
            (cutoff, "gpt", 7L), (cutoff.AddDays(-1), "expired", 900L), (today.AddDays(1), "future", 800L)]);
        var cursor = MetricsSnapshot(today, [(new DateOnly(2026, 12, 31), "cursor", 30L)]) with { CoveredDays = new HashSet<DateOnly> { cursorDay } };
        var merged = ProviderHistory.Merge(new Dictionary<string, TokenHistorySnapshot> { [ProviderIds.Codex] = known, [ProviderIds.Cursor] = cursor });
        var panel = new ProviderOverview(new UiTheme(true, false, false), () => today);
        panel.Update(merged);
        Check(!panel.DisplayedPeriod.HasKnownTotal && MetricText(panel).Contains("—"), "Cursor missing coverage became today's zero.");
        Check(!MetricText(panel).Any(t => t.Contains("Cobertura incompleta") || t.Contains("Historial parcial")), "A redundant coverage banner is visible.");
        var history = new MetricsHistory(merged, today);
        Check(history.Read(cursorDay, cursorDay, today).HasKnownTotal && history.Read(cursorDay, cursorDay, today).Total == 0,
            "A fully observed zero was hidden.");
        var complete = ProviderHistory.Merge(new Dictionary<string, TokenHistorySnapshot> { [ProviderIds.Codex] = known });
        var interrupted = new MetricsHistory(complete with { Partial = true, CatchingUp = true }, today).Read(cursorDay, cursorDay, today);
        Check(interrupted.Partial && interrupted.CatchingUp, "An incomplete combined refresh lost its history status.");
        panel.Select(UsageView.Week);
        panel.ChoosePeriod(new DateOnly(2027, 1, 1));
        Check(panel.PeriodStart == new DateOnly(2026, 12, 28) && panel.DisplayedPeriod.Total == 120 && panel.DisplayedPeriod.Partial
            && MetricText(panel).Any(t => t.Contains("28 dic 2026") && t.Contains("3 ene 2027")), "Cross-year week lost dates, cached activity, or coverage warning.");
        panel.Select(UsageView.Quotas);
        Check(panel.DisplayedPeriod.Total == 120 && panel.DisplayedPeriod.MissingProviders.SequenceEqual([ProviderIds.Cursor]), "Quota coverage differs from the chosen week.");
        panel.Select(UsageView.Week);
        panel.ChoosePeriod(cutoff);
        Check(panel.DisplayedPeriod.Total == 7 && panel.DisplayedPeriod.Clipped && !MetricButton(panel, "previous").IsEnabled,
            "The week crossing retention was skipped or included expired data.");
        panel.Select(UsageView.Calendar);
        panel.ChoosePeriod(cutoff);
        Check(panel.DisplayedPeriod.Total == 7 && panel.DisplayedPeriod.Clipped && !MetricButton(panel, "previous").IsEnabled,
            "The month crossing retention was skipped or included expired data.");
        return Task.CompletedTask;
    });

    private static Task MetricsNavigationIoAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(async () =>
    {
        var today = new DateOnly(2026, 11, 17);
        var client = new FakeUsageClient();
        var provider = new FakeQuotaProvider();
        var auth = Snapshot("u", "a", "w", "1", 1700000000); SeedProfiles(paths, auth, ("Personal", auth));
        using var service = new AICountsManagerService(paths, new FakeProcessController(false), new NoPollingAppServer(), client, false, provider);
        using var form = new WidgetForm(service, new UiTheme(true, false, false), false, () => today);
        form.Visual.Topmost = false; form.Visual.Left = form.Visual.Top = -20000;
        form.ApplyState(service.BuildDashboardState());
        form.SetHistoryPreview(ReferenceMetricsHistory());
        form.Visual.Show();
        var panel = UiField<ProviderOverview>(form, "_overview");
        string[] Files() => Directory.EnumerateFiles(paths.AppHome, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(path => path + "|" + File.GetLastWriteTimeUtc(path).Ticks).ToArray();
        var before = Files();
        UiClick(MetricButton(panel, "provider-claude"));
        panel.Select(UsageView.Week);
        var wed = new DateOnly(2026, 11, 11);
        var weekPicker = OpenMetricPicker(panel);
        var futureDate = PickerControl(weekPicker, "date-" + today.AddDays(1).DayNumber);
        Check(!PickerControl(weekPicker, "next").IsEnabled && !futureDate.IsEnabled &&
            (futureDate.Background is null || futureDate.Background is M.SolidColorBrush { Color.A: 0 }),
            "The weekly selector allows or highlights future dates.");
        UiClick(PickerControl(weekPicker, "previous"));
        Check(Descendants(weekPicker).OfType<C.TextBlock>().Any(label => label.Text == "Octubre 2026"), "The weekly selector did not navigate across months.");
        UiClick(PickerControl(weekPicker, "next"));
        UiClick(PickerControl(weekPicker, "date-" + wed.DayNumber));
        Check(panel.PeriodStart == new DateOnly(2026, 11, 9) && !panel.PickerOpen, "Selecting a date did not navigate to its week.");
        UiClick(MetricButton(panel, "week-" + wed.DayNumber));
        var week = panel.PeriodStart;
        panel.Select(UsageView.Quotas);
        panel.Select(UsageView.Calendar);
        var calendar = OpenMetricPicker(panel);
        Check(!PickerControl(calendar, "next").IsEnabled, "The monthly selector allows future years.");
        UiClick(PickerControl(calendar, "previous"));
        Check(!PickerControl(calendar, "previous").IsEnabled &&
            !PickerControl(calendar, "date-" + new DateOnly(2025, 10, 1).DayNumber).IsEnabled &&
            PickerControl(calendar, "date-" + new DateOnly(2025, 11, 1).DayNumber).IsEnabled, "The monthly selector lost the partially retained month.");
        UiClick(PickerControl(calendar, "next"));
        UiClick(PickerControl(calendar, "date-" + new DateOnly(2026, 10, 1).DayNumber));
        Check(panel.PeriodStart == new DateOnly(2026, 10, 1) && !panel.PickerOpen, "Selecting a month did not update the calendar view.");
        UiClick(MetricButton(panel, "next"));
        UiClick(MetricButton(panel, "month-" + today.DayNumber));
        panel.Select(UsageView.Week);
        Check(client.Calls == 0 && provider.Calls == 0 && before.SequenceEqual(Files()) && service.History.UpdatedAt is null,
            "A local metric action wrote files, queried quotas or read the history.");
        var key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, W.PresentationSource.FromVisual(form.Visual)!,
            Environment.TickCount, System.Windows.Input.Key.F5) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
        var refresh = (C.Button)form.Visual.FindName("RefreshButton");
        form.Visual.RaiseEvent(key);
        await EventuallyAsync(() => Task.FromResult(refresh.IsEnabled && client.Calls == 1));
        Check(panel.PeriodStart == week && panel.SelectedDay == wed && panel.SelectedView == UsageView.Week, "F5 reset the displayed period or day.");
        var refreshed = panel.DisplayedPeriod.Total;
        panel.Select(UsageView.Quotas);
        Check(panel.PeriodStart == week && panel.DisplayedPeriod.Total == refreshed, "F5 desynchronized Week and Quotas.");
    }));

    private static Task MetricsAppearanceAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        using var service = CreateService(paths);
        var today = new DateOnly(2026, 11, 17);
        foreach (var dark in new[] { true, false })
        {
            var theme = new UiTheme(dark, false, false, TaskbarColor: M.Colors.Teal, SystemAccent: M.Colors.Gold);
            var secondAccent = theme with { SystemAccent = M.Colors.Magenta };
            var palette = Enumerable.Range(0, 2).Select(index => ProviderIcons.Color(ProviderIds.Codex, theme, index)).ToArray();
            Check(theme.Accent != secondAccent.Accent && palette[0] != palette[1] &&
                palette.SequenceEqual(Enumerable.Range(0, 2).Select(index => ProviderIcons.Color(ProviderIds.Codex, secondAccent, index))),
                "The Codex palette changes with the Windows accent or uses identical quota colors.");
            var icon = Descendants(ProviderIcons.Create(ProviderIds.Codex, secondAccent)).OfType<System.Windows.Shapes.Path>().Single();
            Check(((M.SolidColorBrush)icon.Fill).Color == theme.Text, "The Codex icon no longer uses its original monochrome color.");
            var google = Descendants(ProviderIcons.Create(ProviderIds.Antigravity, theme)).OfType<C.Image>().Single();
            var nextGoogle = Descendants(ProviderIcons.Create(ProviderIds.Antigravity, secondAccent)).OfType<C.Image>().Single();
            Check(google.Source is M.Imaging.BitmapSource { IsFrozen: true, PixelWidth: <= 128 } && ReferenceEquals(google.Source, nextGoogle.Source),
                "The full-color Antigravity artwork was tinted or decoded again.");
            using var row = new AccountRow(secondAccent);
            row.Update(SampleProfile("Personal", true), false);
            Check(UiField<C.Border[]>(row, "_fills").Select(fill => ((M.SolidColorBrush)fill.Background).Color).SequenceEqual(palette),
                "The Codex quota card does not use the provider palette.");

            using var form = new WidgetForm(service, theme, false, () => today);
            form.Visual.Topmost = false; form.Visual.Left = form.Visual.Top = -20000;
            form.SetHistoryPreview(ReferenceMetricsHistory()); form.Visual.Show();
            var panel = UiField<ProviderOverview>(form, "_overview");
            var firstDot = Descendants(panel).OfType<System.Windows.Shapes.Ellipse>().First();
            Check(((M.SolidColorBrush)firstDot.Fill).Color == palette[0], "The Codex legend does not match the provider palette.");
            panel.Select(UsageView.Calendar);
            UiClick(MetricButton(panel, "month-" + today.DayNumber));
            form.Visual.UpdateLayout();
            W.Rect Bounds(W.FrameworkElement item) => new(item.TranslatePoint(new W.Point(), panel), item.RenderSize);
            W.Rect Tile(DateOnly date)
            {
                var cell = MetricButton(panel, "month-" + date.DayNumber);
                var tile = Bounds((W.FrameworkElement)cell.Template.FindName("DayTile", cell));
                var number = Bounds((W.FrameworkElement)cell.Template.FindName("DayNumber", cell));
                Check(Math.Abs(tile.Left + tile.Width / 2 - number.Left - number.Width / 2) <= 1 &&
                    Math.Abs(tile.Top + tile.Height / 2 - 1.5 - number.Top - number.Height / 2) <= 1,
                    $"Off-center calendar number on {date}.");
                return tile;
            }
            var chosen = Tile(today);
            var left = Tile(today.AddDays(-1));
            var above = Tile(today.AddDays(-7));
            var previousDay = today.AddDays(-1);
            UiClick(MetricButton(panel, "month-" + previousDay.DayNumber));
            form.Visual.UpdateLayout();
            var todayButton = MetricButton(panel, "month-" + today.DayNumber);
            var selectedButton = MetricButton(panel, "month-" + previousDay.DayNumber);
            static C.Border Mark(C.Button day) => (C.Border)day.Template.FindName("SelectionMark", day);
            var mark = Mark(selectedButton);
            Check(mark.IsVisible && mark.ActualHeight == 1 && mark.ActualWidth < left.Width &&
                ((M.SolidColorBrush)mark.Background).Color == theme.Accent && Bounds(mark).Top >= Tile(previousDay).Bottom &&
                !Mark(todayButton).IsVisible && ((C.TextBlock)todayButton.Content).TextDecorations == W.TextDecorations.Underline,
                "The selected date needs a thin accent below its tile, distinct from today.");
            var selectedTile = (C.Grid)selectedButton.Template.FindName("DayTile", selectedButton);
            Check(selectedTile.Children.OfType<C.Border>().All(border => border.BorderThickness == new W.Thickness(0)),
                "A selection or hover border surrounds the calendar number.");
            UiClick(selectedButton);
            form.Visual.UpdateLayout();
            Check(!Mark(MetricButton(panel, "month-" + previousDay.DayNumber)).IsVisible, "Deselecting left a calendar mark.");
            Check(chosen.Width <= 20 && chosen.Height <= 16 && chosen.Left - left.Right >= 3 &&
                chosen.Top - above.Bottom >= 3, "Calendar tiles or selection borders overlap.");
            var visible = MetricButtons(panel).Where(p => p.Key.StartsWith("month-")).Select(p => p.Value).ToArray();
            static double Light(M.Brush brush)
            {
                var c = ((M.SolidColorBrush)brush).Color;
                return .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB;
            }
            var levels = visible.Select(cell => Light(cell.Background)).Distinct().Order().ToArray();
            Check(levels.Length == 5 && levels.Zip(levels.Skip(1), (a, b) => (b + .05) / (a + .05)).All(ratio => ratio >= 1.5),
                "Adjacent calendar intensities blend together.");
            Check(visible.All(cell =>
            {
                var fill = Light(cell.Background); var ink = Light(cell.Foreground);
                return (Math.Max(fill, ink) + .05) / (Math.Min(fill, ink) + .05) >= 4.5;
            }), "A calendar numeral has insufficient contrast.");
            var frame = OpenMetricPicker(panel);
            var button = PickerControl(frame, "date-" + new DateOnly(2026, 11, 1).DayNumber);
            Check(((M.SolidColorBrush)button.Foreground).Color == theme.Text &&
                ((M.SolidColorBrush)frame.Background).Color == theme.Surface && button.Style is not null &&
                button.BorderThickness == new W.Thickness(0) && button.Content is C.TextBlock { TextDecorations: var currentDateMark }
                && currentDateMark == W.TextDecorations.Underline,
                "The monthly selector did not inherit the app theme.");
        }
        return Task.CompletedTask;
    }));

    private static Task WidgetDialogsAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        using var service = CreateService(paths);
        var theme = new UiTheme(true, false, false);
        using var form = new WidgetForm(service, theme, false);
        form.Visual.Topmost = false; form.Visual.Left = form.Visual.Top = -20000; form.Visual.Show();
        var input = new C.TextBox { Text = "Personal", MaxLength = 64 };
        var rename = WidgetDialog.Create(form.Visual, theme, "Renombrar cuenta", "Nombre del perfil", "Guardar", input);
        var editReady = false;
        rename.Loaded += (_, _) =>
        {
            editReady = input.SelectionLength == input.Text.Length &&
                input.Template.FindName("PART_ContentHost", input) is C.ScrollViewer &&
                input.Template.FindName("Field", input) is C.Border;
            var save = Descendants(rename).OfType<C.Button>().Single(button => button.IsDefault && Equals(button.Content, "Guardar"));
            rename.Dispatcher.BeginInvoke(new Action(() => { input.Text = "Trabajo"; UiClick(save); }));
        };
        Check(rename.ShowDialog() == true && editReady && input.Text == "Trabajo", "The custom name field lost its editor, selection or confirmation.");

        var remove = WidgetDialog.Create(form.Visual, theme, "Eliminar perfil", "Se conservará una copia local.", "Eliminar", null, destructive: true);
        var cancel = Descendants(remove).OfType<C.Button>().Single(button => button.IsCancel);
        remove.Loaded += (_, _) => remove.Dispatcher.BeginInvoke(new Action(() => UiClick(cancel)));
        Check(remove.ShowDialog() == false, "The custom destructive confirmation lost cancellation.");
        return Task.CompletedTask;
    }));

    private static Task MetricsMaterialAsync() => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        using var service = CreateService(paths);
        foreach (var (transparency, contrast) in new[] { (true, false), (false, false), (true, true) })
        {
            var theme = new UiTheme(true, transparency, contrast, SystemAccent: M.Colors.DodgerBlue);
            using var form = new WidgetForm(service, theme, false);
            form.ApplyState(SampleState());
            form.Visual.Topmost = false; form.Visual.Left = form.Visual.Top = -20000;
            form.Visual.Show();
            var shell = (C.Border)form.Visual.FindName("Shell");
            var brush = (M.SolidColorBrush)shell.Background;
            var backdrop = WindowMaterial.ReadBackdrop(form.Handle);
            if (form.AcrylicEnabled)
                Check(brush.Color.A is > 0 and < 255 && brush.Color.B > brush.Color.R && ((M.SolidColorBrush)form.Visual.Background).Color.A == 0 && backdrop == 3 && transparency && !contrast,
                    "The shell lost the translucent Windows accent or its native DWM material.");
            else
                Check(brush.Color == theme.Base, "The window did not fall back to the accessible solid background.");
            var bounds = (form.Visual.Left, form.Visual.Top, form.Visual.Width, form.Visual.Height);
            form.ShowSettings(true);
            Check(ReferenceEquals(brush, shell.Background) && backdrop == WindowMaterial.ReadBackdrop(form.Handle)
                && bounds == (form.Visual.Left, form.Visual.Top, form.Visual.Width, form.Visual.Height), "Settings changed the actual window bounds or shell material.");
            Console.WriteLine($"MATERIAL transparency={transparency} highContrast={contrast} active={form.AcrylicEnabled} DWM={backdrop} tintAlpha={brush.Color.A}");
        }
        return Task.CompletedTask;
    }));

    private static Task RenderMetricsAsync(string output) => InTemporaryStoreAsync(paths => RunOnUiThreadAsync(() =>
    {
        Directory.CreateDirectory(output);
        var date = new DateOnly(2026, 11, 17);
        using var service = CreateService(paths);
        using var form = CreateMetricsDemo(service, acrylic: false);
        form.Visual.Topmost = false; form.Visual.Left = form.Visual.Top = -20000;
        form.Visual.Show(); form.Visual.UpdateLayout();
        var panel = UiField<ProviderOverview>(form, "_overview");
        UiClick(MetricButton(panel, "provider-claude"));
        SaveResetDemo(form.Visual, Path.Combine(output, "hoy.png"));
        panel.Select(UsageView.Week);
        panel.ChoosePeriod(date.AddDays(-7));
        UiClick(MetricButton(panel, "week-" + new DateOnly(2026, 11, 11).DayNumber));
        form.Visual.UpdateLayout();
        SaveResetDemo(form.Visual, Path.Combine(output, "semana.png"));
        panel.Select(UsageView.Quotas);
        form.Visual.UpdateLayout();
        SaveResetDemo(form.Visual, Path.Combine(output, "cuotas.png"));
        panel.Select(UsageView.Calendar);
        form.Visual.UpdateLayout();
        SaveResetDemo(form.Visual, Path.Combine(output, "calendario.png"), panel);
        UiClick(MetricButton(panel, "month-" + date.AddDays(-1).DayNumber));
        form.Visual.UpdateLayout();
        SaveResetDemo(form.Visual, Path.Combine(output, "calendario-seleccion.png"), panel);
        SaveElement(OpenMetricPicker(panel), Path.Combine(output, "selector-mes-oscuro.png"));
        panel.ClosePicker();
        panel.Select(UsageView.Week);
        form.Visual.UpdateLayout();
        SaveElement(OpenMetricPicker(panel), Path.Combine(output, "selector-semana-oscuro.png"));
        panel.ClosePicker();
        using var light = new WidgetForm(service, new UiTheme(false, false, false), false, () => date);
        light.Visual.Topmost = false; light.Visual.Left = light.Visual.Top = -20000;
        light.SetHistoryPreview(ReferenceMetricsHistory()); light.Visual.Show();
        var lightPanel = UiField<ProviderOverview>(light, "_overview");
        lightPanel.Select(UsageView.Calendar); light.Visual.UpdateLayout();
        SaveResetDemo(light.Visual, Path.Combine(output, "calendario-claro.png"), lightPanel);
        UiClick(MetricButton(lightPanel, "month-" + date.AddDays(-1).DayNumber));
        light.Visual.UpdateLayout();
        SaveResetDemo(light.Visual, Path.Combine(output, "calendario-seleccion-claro.png"), lightPanel);
        SaveElement(OpenMetricPicker(lightPanel), Path.Combine(output, "selector-mes-claro.png"));
        lightPanel.ClosePicker();
        lightPanel.Select(UsageView.Week); light.Visual.UpdateLayout();
        SaveElement(OpenMetricPicker(lightPanel), Path.Combine(output, "selector-semana-claro.png"));
        lightPanel.ClosePicker();
        void RenderDialog(W.Window dialog, string name)
        {
            dialog.Show();
            try { SaveResetDemo(dialog, Path.Combine(output, name)); }
            finally { dialog.Close(); }
        }
        RenderDialog(WidgetDialog.Create(form.Visual, UiField<UiTheme>(form, "_theme"), "Renombrar cuenta", "Nombre del perfil", "Guardar",
            new C.TextBox { Text = "Personal", MaxLength = 64 }), "dialogo-nombre-oscuro.png");
        RenderDialog(WidgetDialog.Create(light.Visual, UiField<UiTheme>(light, "_theme"), "Eliminar perfil",
            "Se eliminará «Personal» de AICountsManager y se conservará una copia local. Tu cuenta de OpenAI no se eliminará.",
            "Eliminar", null, destructive: true), "dialogo-eliminar-claro.png");
        return Task.CompletedTask;
    }));

    private static WidgetForm CreateMetricsDemo(AICountsManagerService service, bool acrylic)
    {
        var date = new DateOnly(2026, 11, 17);
        var now = DateTimeOffset.UtcNow;
        var theme = new UiTheme(true, acrylic, false, M.Color.FromRgb(29, 45, 46), M.Color.FromRgb(76, 122, 122));
        var form = new WidgetForm(service, theme, false, () => date);
        form.Visual.Height = 710;
        var personal = SampleProfile("Personal", true) with { PlanType = "prolite", Email = "personal@ejemplo.com", SessionLimitNotApplicable = true,
            WeeklyWindow = new(28, 10080, now.AddDays(4).AddHours(17).AddMinutes(15).ToUnixTimeSeconds()), WeeklyRemainingPercent = 72, CheckedAt = now.ToString("O") };
        var claude = new ProviderUsage(ProviderIds.Claude, "example", "Claude personal", "claude@ejemplo.com", "Pro", now.ToString("O"), "ok", null,
            [new("five_hour", "Claude", "Sesión · 5 h", 14, 300, now.AddHours(2).AddMinutes(12).AddSeconds(15).ToUnixTimeSeconds()),
             new("seven_day", "Claude", "Semanal", 42, 10080, now.AddDays(3).AddHours(4).ToUnixTimeSeconds())]);
        form.ApplyState(SampleState() with { ActiveProfile = personal, Profiles = [personal], OtherAccounts = [claude, SampleAntigravity()] });
        form.SetHistoryPreview(ReferenceMetricsHistory());
        return form;
    }

    private static TokenHistorySnapshot ReferenceMetricsHistory()
    {
        var month = new DateOnly(2026, 11, 1);
        var today = month.AddDays(16);
        var sources = new Dictionary<string, List<(DateOnly Day, string Model, long Count)>>
        { [ProviderIds.Codex] = [], [ProviderIds.Claude] = [], [ProviderIds.Antigravity] = [] };
        void Add(int day, long codex, long claude, long agy)
        {
            var date = month.AddDays(day - 1);
            sources[ProviderIds.Codex].Add((date, "GPT", codex));
            sources[ProviderIds.Claude].Add((date, "Claude Sonnet", claude));
            sources[ProviderIds.Antigravity].Add((date, "Gemini Pro", agy));
        }
        long[] early = [72_000, 74_200, 85_200, 167_400, 47_900, 63_100];
        for (var i = 0; i < early.Length; i++) Add(2 + i, early[i] / 2, early[i] / 4, early[i] / 4);
        long[] daily = [98_000, 176_000, 240_600, 142_000, 209_000, 49_000, 66_200];
        long[] codex = [61_000, 85_000, 143_000, 85_000, 117_000, 25_500, 42_600];
        long[] claude = [23_000, 60_000, 67_000, 42_000, 59_000, 16_000, 12_000];
        for (var i = 0; i < daily.Length; i++) Add(9 + i, codex[i], claude[i], daily[i] - codex[i] - claude[i]);
        Add(16, 70_000, 30_000, 28_300);
        Add(17, 70_600, 42_400, 24_800);
        sources[ProviderIds.Claude].Add((today, "Claude Opus", 9_000));
        return ProviderHistory.Merge(sources.ToDictionary(p => p.Key, p => MetricsSnapshot(today, p.Value)));
    }

    private static TokenHistorySnapshot MetricsSnapshot(DateOnly asOf, IEnumerable<(DateOnly Day, string Model, long Count)> tokens)
    {
        var days = tokens.GroupBy(row => row.Day).Select(group => new TokenDay(group.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            group.ToDictionary(row => row.Model, row => row.Count))).ToArray();
        var stamp = new DateTimeOffset(asOf.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Local));
        return new(days, false, stamp.ToString("O"), null);
    }
}
