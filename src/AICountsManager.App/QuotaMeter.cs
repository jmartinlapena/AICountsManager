using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;

namespace AICountsManager;

// One meter for every provider. Keep the same elements across refreshes and resizes.
internal sealed class QuotaMeter : C.StackPanel
{
    internal C.Border Track { get; } = new() { Height = 5, CornerRadius = new(3), Margin = new(0, 3, 0, 2) };
    internal C.Border Fill { get; } = new() { CornerRadius = new(3), HorizontalAlignment = W.HorizontalAlignment.Left };
    internal C.Border Marker { get; } = new() { Width = 2, Height = 9, HorizontalAlignment = W.HorizontalAlignment.Left, VerticalAlignment = W.VerticalAlignment.Center };
    internal QuotaResetBadge Badge { get; } = new();
    internal C.TextBlock Percent { get; } = Text(11.5, true);
    internal C.TextBlock Forecast { get; } = Text(10.5);
    internal C.TextBlock Reset { get; } = Text(10.5);
    private readonly C.TextBlock _label = Text(11.5, true);
    private QuotaDisplay? _display;

    internal QuotaMeter()
    {
        System.Windows.Documents.Typography.SetNumeralAlignment(this, W.FontNumeralAlignment.Tabular);
        var heading = new C.DockPanel { HorizontalAlignment = W.HorizontalAlignment.Left };
        C.DockPanel.SetDock(Badge, C.Dock.Right);
        heading.Children.Add(Badge);
        heading.Children.Add(_label);
        Children.Add(Pair(heading, Forecast));
        var bar = new C.Grid();
        bar.Children.Add(Fill);
        bar.Children.Add(Marker);
        Track.Child = bar;
        Track.SizeChanged += (_, _) => PlaceBar();
        Children.Add(Track);
        Children.Add(Pair(Percent, Reset));
    }

    private static C.Grid Pair(W.FrameworkElement left, W.FrameworkElement right)
    {
        var grid = new C.Grid();
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = W.GridLength.Auto });
        grid.Children.Add(left);
        C.Grid.SetColumn(right, 1);
        right.Margin = new(5, 0, 0, 0);
        grid.Children.Add(right);
        return grid;
    }

    private static C.TextBlock Text(double size, bool bold = false) => new()
    {
        FontSize = size, FontWeight = bold ? W.FontWeights.SemiBold : W.FontWeights.Normal,
        VerticalAlignment = W.VerticalAlignment.Center, TextTrimming = W.TextTrimming.CharacterEllipsis
    };

    internal void Update(string label, UsageWindow? window, double? remaining, bool fresh, string? checkedAt,
        UiTheme theme, M.Color color, DateTimeOffset displayedAt, string? fallback = null)
    {
        var display = QuotaDisplay.Create(window, remaining, fresh, displayedAt, checkedAt);
        var ink = theme.QuotaColor(display.Severity, color);
        _label.Text = label;
        _label.Foreground = UiTheme.Brush(theme.Text);
        Percent.Text = display.RemainingText + (display.Remaining.HasValue ? " restante" : "");
        Percent.Foreground = UiTheme.Brush(!display.Remaining.HasValue ? theme.Muted : theme.CardText(ink));
        Reset.Text = display.ResetText ?? fallback ?? "Sin fecha";
        Reset.Foreground = UiTheme.Brush(theme.Muted);
        Forecast.Text = display.ForecastText;
        Forecast.Foreground = UiTheme.Brush(display.AtRisk ? theme.Warning : theme.Muted);
        Forecast.Tag = display.Pace is null ? null : "weekly-forecast";
        Forecast.Visibility = display.Pace is null ? W.Visibility.Collapsed : W.Visibility.Visible;
        Badge.Update(display.ResetNotice, theme, color);
        Track.Background = UiTheme.Brush(theme.Text, theme.HighContrast ? (byte)90 : theme.Dark ? (byte)26 : (byte)22);
        Fill.Background = UiTheme.Brush(ink);
        Marker.Background = UiTheme.Brush(theme.Text, theme.HighContrast ? (byte)220 : (byte)170);
        Marker.Visibility = display.Reference is null ? W.Visibility.Collapsed : W.Visibility.Visible;
        Marker.Tag = display.Reference is null ? null : "weekly-pace-marker";
        W.Automation.AutomationProperties.SetName(this, $"{label} · {Percent.Text} · {Reset.Text} {Forecast.Text}".TrimEnd());
        _display = display;
        PlaceBar();
    }

    private void PlaceBar()
    {
        if (_display is null) return;
        Fill.Width = _display.FillWidth(Track.ActualWidth);
        if (_display.Reference is not null) Marker.Margin = new(_display.MarkerOffset(Track.ActualWidth), -2, 0, -2);
    }
}
