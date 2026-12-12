using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using Automation = System.Windows.Automation.AutomationProperties;

namespace AICountsManager;

internal abstract class AccountCard : C.Border, IDisposable
{
    protected UiTheme Theme { get; private set; }
    protected DateTimeOffset DisplayedAt { get; set; }
    protected readonly AvailableResetsView _resets = new();
    protected readonly C.ContextMenu _menu = new();
    protected readonly C.TextBlock _plan = Text(10, true), _name = Text(13.5, true), _notice = Text(10.5);
    protected readonly C.Border _planBadge = new() { Padding = new(6, 2, 6, 2), Margin = new(6, 0, 0, 0), CornerRadius = new(5), VerticalAlignment = W.VerticalAlignment.Center };
    protected readonly C.StackPanel Body = new();

    private readonly C.TextBlock _email = Text(11), _state = Text(10.5, true), _updated = Text(10);
    private readonly C.ContentControl _logo = new() { VerticalAlignment = W.VerticalAlignment.Center };
    private readonly C.StackPanel _stack = new();
    private readonly C.StackPanel _status = new() { VerticalAlignment = W.VerticalAlignment.Center };
    private readonly C.Grid _header = new();
    private readonly C.Button _activate = new() { Content = "Activar", FontSize = 11, FontWeight = W.FontWeights.SemiBold, MinHeight = 26, Padding = new(10, 3, 10, 3) };
    private readonly C.Button _more = new() { Content = "\uE712", FontFamily = new M.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, Width = 25, MinHeight = 28, Padding = new(0), Margin = new(4, 0, -4, 0) };
    private readonly C.MenuItem _delete = new() { Header = "Eliminar perfil" };
    private string? _id;
    private string? _provider;
    private bool _busy;

    public bool IsDisposed { get; private set; }
    public bool MenuOpen => _menu.IsOpen;
    public event Func<string, Task>? ActivateRequested, RenameRequested, DeleteRequested;

    protected AccountCard(UiTheme theme)
    {
        Theme = theme;
        CornerRadius = new(13);
        Padding = new(13, 9, 13, 9);
        Margin = new(0, 0, 0, 7);
        BorderThickness = new(1);
        Child = _stack;
        _header.ColumnDefinitions.Add(new());
        _header.ColumnDefinitions.Add(new() { Width = W.GridLength.Auto });
        _header.ColumnDefinitions.Add(new() { Width = W.GridLength.Auto });
        var identity = new C.DockPanel { Margin = new(0, 0, 7, 0) };
        identity.Children.Add(_logo);
        var lines = new C.StackPanel();
        var title = new C.Grid { HorizontalAlignment = W.HorizontalAlignment.Left };
        title.ColumnDefinitions.Add(new());
        title.ColumnDefinitions.Add(new() { Width = W.GridLength.Auto });
        title.Children.Add(_name);
        _planBadge.Child = _plan;
        C.Grid.SetColumn(_planBadge, 1);
        title.Children.Add(_planBadge);
        lines.Children.Add(title);
        _email.Margin = new(0, 1, 0, 0);
        lines.Children.Add(_email);
        identity.Children.Add(lines);
        _header.Children.Add(identity);
        _state.HorizontalAlignment = _updated.HorizontalAlignment = W.HorizontalAlignment.Right;
        _status.Children.Add(_state);
        _status.Children.Add(_updated);
        C.Grid.SetColumn(_status, 1);
        _header.Children.Add(_status);
        C.Grid.SetColumn(_more, 2);
        _stack.Children.Add(_header);
        Body.Margin = new(0, 7, 0, 0);
        _stack.Children.Add(Body);
        _notice.Margin = new(0, 7, 0, 0);
        _stack.Children.Add(_notice);

        var rename = new C.MenuItem { Header = "Renombrar" };
        AccountMenuStyle.Apply(_menu);
        _menu.Items.Add(rename);
        _menu.Items.Add(_delete);
        _more.Click += (_, _) => { _menu.PlacementTarget = _more; _menu.IsOpen = true; };
        _activate.Click += async (_, _) => await Run(ActivateRequested);
        rename.Click += async (_, _) => await Run(RenameRequested);
        _delete.Click += async (_, _) => await Run(DeleteRequested);
        ApplyMenuTheme();
    }

    private Task Run(Func<string, Task>? action) =>
        !_busy && !IsDisposed && _id is { } id && action is not null ? action(id) : Task.CompletedTask;

    protected static C.TextBlock Text(double size, bool bold = false) => new()
    {
        FontSize = size, FontWeight = bold ? W.FontWeights.SemiBold : W.FontWeights.Normal,
        TextTrimming = W.TextTrimming.CharacterEllipsis, VerticalAlignment = W.VerticalAlignment.Center
    };

    protected void Identity(string provider, string? id, string name, string? email, string? plan, bool active,
        string updated, string? notice, ResetInventory? inventory, bool current = false)
    {
        if (_provider != provider) _logo.Content = ProviderIcons.Create(provider, Theme, 26);
        if (_id != id || _provider != provider) _menu.IsOpen = false;
        _id = id;
        _provider = provider;
        var color = ProviderIcons.Color(provider, Theme);
        var managed = id is not null;
        var title = provider == ProviderIds.Codex ? name : ProviderIds.Name(provider) + " · " + name;
        Automation.SetName(this, "Cuenta " + title);
        Automation.SetName(_activate, "Activar " + name);
        Automation.SetName(_more, "Opciones de " + name);
        Background = Theme.CardBrush;
        BorderBrush = UiTheme.Brush(Theme.HighContrast ? Theme.Text : active ? color : Theme.Text,
            Theme.HighContrast ? (byte)255 : active ? (byte)94 : (byte)18);
        _name.Text = name;
        _name.Foreground = UiTheme.Brush(Theme.Text);
        _plan.Text = plan ?? "";
        _plan.MaxWidth = 100;
        _plan.Foreground = UiTheme.Brush(Theme.HighContrast ? Theme.Text : color);
        _planBadge.Visibility = _plan.Text.Length == 0 ? W.Visibility.Collapsed : W.Visibility.Visible;
        _planBadge.Background = UiTheme.Brush(color, Theme.HighContrast ? (byte)0 : (byte)24);
        _email.Text = !string.IsNullOrWhiteSpace(email) ? email : managed ? "Perfil local" : "Solo consulta";
        _email.Foreground = _updated.Foreground = UiTheme.Brush(Theme.Muted);
        _state.Text = active ? "●  Activa" : current ? "Sesión actual" : "";
        _state.Foreground = UiTheme.Brush(active ? Theme.Positive : Theme.Muted);
        _state.Visibility = active || current ? W.Visibility.Visible : W.Visibility.Collapsed;
        _updated.Text = updated;
        _updated.Visibility = active || !managed ? W.Visibility.Visible : W.Visibility.Collapsed;
        _activate.Foreground = UiTheme.Brush(Theme.HighContrast ? Theme.Text : Theme.Accent);
        _activate.Background = UiTheme.Brush(Theme.Accent, Theme.HighContrast ? (byte)0 : (byte)25);
        if (managed && !active)
        {
            if (_activate.Parent is null) _status.Children.Add(_activate);
        }
        else if (_activate.Parent is not null) _status.Children.Remove(_activate);
        if (managed && _more.Parent is null) _header.Children.Add(_more);
        if (!managed && _more.Parent is not null) _header.Children.Remove(_more);
        _delete.IsEnabled = !active;
        _notice.Foreground = UiTheme.Brush(Theme.Warning);
        _notice.Text = notice ?? "";
        _notice.Visibility = string.IsNullOrWhiteSpace(notice) ? W.Visibility.Collapsed : W.Visibility.Visible;
        if (inventory is not null && _resets.Parent is null)
        {
            _resets.Margin = new(0, 5, 0, -3);
            _stack.Children.Insert(1, _resets);
        }
        _resets.Update(inventory, Theme, DisplayedAt, provider);
        if (inventory is null && _resets.Parent is not null) _stack.Children.Remove(_resets);
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _activate.IsEnabled = _more.IsEnabled = !busy;
        if (busy) _menu.IsOpen = false;
    }

    private void ApplyMenuTheme()
    {
        Theme.Apply(_menu.Resources, false);
        _menu.Background = UiTheme.Brush(Theme.Surface);
        _menu.Foreground = UiTheme.Brush(Theme.Text);
    }

    public void SetTheme(UiTheme theme)
    {
        if (theme == Theme) return;
        Theme = theme;
        _provider = null;
        ApplyMenuTheme();
        Redraw();
    }

    protected abstract void Redraw();
    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        _menu.IsOpen = false;
        _menu.Items.Clear();
        _menu.PlacementTarget = null;
        ActivateRequested = RenameRequested = DeleteRequested = null;
        Child = null;
    }
}

internal sealed class AccountRow : AccountCard
{
    private ProfileState? _profile;
    internal QuotaMeter[] Meters { get; } = [new(), new()];

    public AccountRow(UiTheme theme) : base(theme)
    {
        foreach (var meter in Meters) Body.Children.Add(meter);
    }

    public void Update(ProfileState profile, bool busy, DateTimeOffset? at = null)
    {
        DisplayedAt = at ?? DateTimeOffset.UtcNow;
        _profile = profile;
        SetBusy(busy);
        Redraw();
    }

    protected override void Redraw()
    {
        if (_profile is not { } p) return;
        var notice = p.Status switch
        {
            "error" => p.Error ?? UsagePresentation.UnknownQuotaError,
            "stale" => "Última lectura · " + p.UpdatedLabel,
            _ => null
        };
        Identity(ProviderIds.Codex, p.Name, p.Name, p.Email, AccountPlan.Label(p.PlanType), p.IsActive, p.UpdatedLabel, notice, p.Resets);
        Meters[0].Visibility = p.SessionLimitNotApplicable ? W.Visibility.Collapsed : W.Visibility.Visible;
        Meters[1].Margin = new(0, p.SessionLimitNotApplicable ? 0 : 6, 0, 0);
        Meters[0].Update("Sesión · 5 h", p.SessionWindow, p.SessionRemainingPercent, p.Status == "ok",
            p.CheckedAt, Theme, ProviderIcons.Color(ProviderIds.Codex, Theme), DisplayedAt, p.SessionResetLabel);
        Meters[1].Update("Semanal", p.WeeklyWindow, p.WeeklyRemainingPercent, p.Status == "ok",
            p.CheckedAt, Theme, ProviderIcons.Color(ProviderIds.Codex, Theme, 1), DisplayedAt, p.WeeklyResetLabel);
    }
}

internal sealed class CurrentProviderCard(UiTheme theme) : AccountCard(theme)
{
    private ProviderUsage? _account;
    private readonly List<(C.TextBlock Heading, QuotaMeter Meter)> _rows = [];

    public void Update(ProviderUsage account, DateTimeOffset? at = null)
    {
        DisplayedAt = at ?? DateTimeOffset.UtcNow;
        _account = account;
        Redraw();
    }

    protected override void Redraw()
    {
        if (_account is not { } a) return;
        var managed = a.Provider == ProviderIds.Claude ? a.ProfileId : null;
        var fresh = a.IsFreshAt(DisplayedAt);
        var notice = a.Error;
        if (!fresh && notice is null)
            notice = managed is not null && !a.IsActive && DateTimeOffset.TryParse(a.CheckedAt, out var checkedAt)
                && checkedAt <= DisplayedAt.AddMinutes(1)
                ? "Última consulta · " + TimeZoneInfo.ConvertTime(checkedAt, TimeZoneInfo.Local).ToString("g")
                : "Última lectura · pendiente de actualizar";
        Identity(a.Provider, managed, a.Name, a.Email, a.Plan?.Replace("Google AI ", ""), a.IsActive,
            UsagePresentation.FormatRelative(a.CheckedAt, DisplayedAt), notice, a.Resets,
            current: a.IsCurrentSession);
        var groups = a.Quotas.GroupBy(q => q.Group).ToArray();
        var index = 0;
        var variant = 0;
        foreach (var group in groups)
        {
            var showGroup = groups.Length > 1 || !string.Equals(group.Key, ProviderIds.Name(a.Provider), StringComparison.OrdinalIgnoreCase);
            var first = true;
            var color = ProviderIcons.Color(a.Provider, Theme, variant++);
            foreach (var quota in group)
            {
                if (index == _rows.Count)
                {
                    var pair = (Heading: Text(11, true), Meter: new QuotaMeter());
                    _rows.Add(pair);
                    Body.Children.Add(pair.Heading);
                    Body.Children.Add(pair.Meter);
                }
                var (heading, meter) = _rows[index];
                var headingVisible = first && showGroup && !string.IsNullOrWhiteSpace(group.Key);
                heading.Visibility = headingVisible ? W.Visibility.Visible : W.Visibility.Collapsed;
                heading.Text = group.Key;
                heading.Foreground = UiTheme.Brush(Theme.Muted);
                heading.Margin = new(0, index == 0 ? 0 : 10, 0, 3);
                meter.Margin = new(0, index == 0 || headingVisible ? 0 : 6, 0, 0);
                meter.Update(quota.Label, quota.Window, 100 - quota.UsedAt(DisplayedAt), fresh, a.CheckedAt, Theme, color, DisplayedAt);
                first = false;
                index++;
            }
        }
        if (_rows.Count > index)
        {
            Body.Children.RemoveRange(index * 2, (_rows.Count - index) * 2);
            _rows.RemoveRange(index, _rows.Count - index);
        }
        Body.Visibility = index == 0 ? W.Visibility.Collapsed : W.Visibility.Visible;
    }
}
