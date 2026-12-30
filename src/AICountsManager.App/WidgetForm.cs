using System.Runtime.InteropServices;
using System.Reflection;
using Microsoft.Win32;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using I = System.Windows.Input;
using Interop = System.Windows.Interop;
using Threading = System.Windows.Threading;

namespace AICountsManager;

// The tray remains WinForms; WPF owns only the translucent, DPI-independent flyout.
internal sealed class WidgetForm : IDisposable
{
    private readonly IWidgetService _service;
    private readonly W.Window _window;
    private UiTheme? _fixedTheme;
    private UiTheme _theme;
    private readonly Dictionary<string, AccountRow> _rows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Threading.DispatcherTimer _clock;
    private DashboardState? _state;
    // Keep countdowns aligned across all rows, filtered totals and theme repaints.
    private DateTimeOffset _displayedAt;
    private readonly ProviderOverview _overview;
    private readonly Dictionary<string, CurrentProviderCard> _externalRows = new();
    private readonly C.ContextMenu _addMenu = new();
    private readonly Dictionary<string, C.CheckBox> _providerToggles = new();
    private readonly Threading.DispatcherTimer _historyTimer;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _historyReading;
    private readonly bool _clockEnabled;
    private CancellationTokenSource? _historyCancellation;

    private bool _trayLayout;
    private bool _busy, _applying, _settingsVisible, _dialogOpen;
    private string? _transientNotice;
    private Interop.HwndSource? _source;
    private EnergySaver? _energySaver;
    public event EventHandler? HideRequested;
    public bool IsDisposed { get; private set; }
    public bool Visible => _window.IsVisible;
    public bool InvokeRequired => !_window.Dispatcher.CheckAccess();
    public IntPtr Handle => new Interop.WindowInteropHelper(_window).EnsureHandle();
    internal W.Window Visual => _window;
    internal IReadOnlyCollection<AccountRow> Rows => _rows.Values;
    internal bool AcrylicEnabled { get; private set; }
    private T Find<T>(string name) where T : W.FrameworkElement => (T)_window.FindName(name);

    public WidgetForm(IWidgetService service, UiTheme? theme = null, bool startClock = true, Func<DateOnly>? metricsDate = null)
    {
        _clockEnabled = startClock;
        _service = service; _fixedTheme = theme; _theme = theme ?? UiTheme.Read();
        using var stream = typeof(WidgetForm).Assembly.GetManifestResourceStream("AICountsManager.WidgetWindow.xaml")
            ?? throw new InvalidOperationException("No se encontró la interfaz de AICountsManager.");
        _window = (W.Window)System.Windows.Markup.XamlReader.Load(stream);
        _overview = new ProviderOverview(_theme, metricsDate);
        var dashboard = Find<C.StackPanel>("DashboardStack");
        dashboard.Children.Insert(0, _overview);
        AccountMenuStyle.Apply(_addMenu);
        var codexAdd = new C.MenuItem { Header = "Añadir cuenta de Codex" };
        codexAdd.Click += async (_, _) => await AddAsync(ProviderIds.Codex);
        _addMenu.Items.Add(codexAdd);
        if (_service.CanManageClaude)
        {
            var claudeAdd = new C.MenuItem { Header = "Añadir cuenta de Claude" };
            claudeAdd.Click += async (_, _) => await AddAsync(ProviderIds.Claude);
            _addMenu.Items.Add(claudeAdd);
        }
        foreach (var provider in _service.CurrentProviders)
        {
            var item = new C.MenuItem { Header = "Conectar " + provider.Name + " actual" };
            item.Click += async (_, _) => await RunAsync(async () => { await _service.SetCurrentProviderEnabledAsync(provider.Id, true); UpdateHistoryPanels(_service.History); return provider.Name + " conectado."; });
            if (provider.Id != ProviderIds.Codex && !(provider.Id == ProviderIds.Claude && _service.CanManageClaude)) _addMenu.Items.Add(item);
            var toggle = new C.CheckBox { Content = provider.Name };
            toggle.Click += async (_, _) =>
            {
                if (!_applying) await RunAsync(async () => { await _service.SetCurrentProviderEnabledAsync(provider.Id, toggle.IsChecked == true); UpdateHistoryPanels(_service.History); return "Proveedor actualizado."; });
            };
            _providerToggles.Add(provider.Id, toggle); Find<C.Panel>("ProviderToggles").Children.Add(toggle);
        }
        _historyTimer = new Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _historyTimer.Tick += async (_, _) => { _historyTimer.Stop(); if (Visible) await UpdateHistoryAsync(); };
        _window.IsVisibleChanged += (_, _) =>
        {
            if (!Visible)
            {
                _overview.ClosePicker();
                _historyTimer.Stop();
                _historyCancellation?.Cancel();
                _clock?.Stop();
                ShowSettings(false);
            }
            else
            {
                if (!_settingsVisible) _overview.RenderPending();
                if (_clockEnabled) _clock?.Start();
            }
        };

        _window.SizeChanged += (_, e) =>
        {
            if (_trayLayout && Visible && e.HeightChanged) AnchorToTray();
        };
        _window.Closing += (_, e) => { if (!IsDisposed) { e.Cancel = true; _window.Hide(); } };
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(_window);
        _window.SourceInitialized += (_, _) =>
        {
            _source = Interop.HwndSource.FromHwnd(Handle);
            _source?.AddHook(WindowMessage);
            _energySaver = new EnergySaver(Handle);
            ApplyTheme();
        };
        _window.Deactivated += (_, _) => _window.Dispatcher.BeginInvoke(() =>
        {
            if (!IsDisposed && !_window.IsActive && !_dialogOpen && !_addMenu.IsOpen && !_overview.PickerOpen && !_rows.Values.Any(r => r.MenuOpen) && !_externalRows.Values.Any(r => r.MenuOpen))
                HideRequested?.Invoke(this, EventArgs.Empty);
        }, Threading.DispatcherPriority.Background);
        _window.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == I.Key.Escape) { if (_overview.PickerOpen) _overview.ClosePicker(); else HideRequested?.Invoke(this, EventArgs.Empty); e.Handled = true; }
            if (e.Key == I.Key.F5 && !_busy) { e.Handled = true; await RefreshAsync(); }
        };
        Click("RefreshButton", async () => await RefreshAsync());
        Click("SettingsButton", () => ShowSettings(!_settingsVisible));
        Click("CancelClaudeEnrollmentButton", async () => await RunAsync(async () => { await _service.CancelProviderAccountAsync(ProviderIds.Claude); return "Alta terminada. Sesiones conservadas."; }));
        Click("CancelEnrollmentButton", async () => await RunAsync(async () => { await _service.CancelProviderAccountAsync(ProviderIds.Codex); return "Alta terminada. Sesiones conservadas."; }));
        Click("AddButton", () => { _addMenu.PlacementTarget = Find<C.Button>("AddButton"); _addMenu.IsOpen = true; });
        Click("EmptyAddButton", () => { _addMenu.PlacementTarget = Find<C.Button>("EmptyAddButton"); _addMenu.IsOpen = true; });
        Click("EmptySettingsButton", () => ShowSettings(true));
        Click("FolderButton", () =>
        {
            try { if (_state is not null) _service.OpenFolder(_state.DataFolder); }
            catch (Exception ex) { ShowError(ex.Message); }
        });
        Click("LogsButton", () =>
        {
            try { if (_state is not null) _service.OpenFolder(_state.LogsFolder); }
            catch (Exception ex) { ShowError(ex.Message); }
        });
        Click("FileModeButton", async () =>
        {
            if (!Confirm("Guardar sesiones en archivo", "Codex guardará sus credenciales localmente para que AICountsManager pueda alternar entre perfiles. Reinicia Codex después de aplicar esta preferencia.", "Configurar")) return;
            await RunAsync(() => { _service.EnsureFileModeConfig(); return Task.FromResult("Configuración guardada. Reinicia Codex para aplicarla."); });
        });
        Find<C.CheckBox>("StrictToggle").Click += async (_, _) =>
        {
            if (!_applying) await RunAsync(async () => { await _service.SetStrictVerificationAsync(Find<C.CheckBox>("StrictToggle").IsChecked == true); return "Preferencia guardada."; });
        };
        Find<C.CheckBox>("StartupToggle").Click += async (_, _) =>
        {
            if (!_applying) await RunAsync(async () =>
            {
                var enabled = Find<C.CheckBox>("StartupToggle").IsChecked == true;
                await Task.Run(() => _service.SetStartupEnabled(enabled)); return "Inicio con Windows actualizado.";
            });
        };
        _clock = new Threading.DispatcherTimer(TimeSpan.FromMinutes(1), Threading.DispatcherPriority.Background,
            (_, _) => { if (Visible && !_busy) { RefreshState(); if (!_settingsVisible) _overview.RenderPending(); } }, _window.Dispatcher);
        _clock.Stop();
        ApplyTheme();
    }
    private void Click(string name, Action action) => Find<C.Button>(name).Click += (_, _) => action();
    public void BeginInvoke(Action action) => _window.Dispatcher.BeginInvoke(() => { if (!IsDisposed) action(); });
    public void Hide() => _window.Hide();
    public void Activate() => _window.Activate();
    private IntPtr WindowMessage(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message is 0x001E or 0x001A) BeginInvoke(() =>
        {
            TimeZoneInfo.ClearCachedData();
            if (Visible) { RefreshState(); if (!_settingsVisible) _overview.RenderPending(); }
        });
        if (message is 0x001A or 0x031A or 0x0320 || EnergySaver.Changed(message, w, l)) BeginInvoke(() =>
        {
            var next = _fixedTheme ?? UiTheme.Read();
            // Setting the DWM dark-mode attribute can itself emit WM_THEMECHANGED.
            // Reapplying an identical material here would create a message/render loop.
            if (next == _theme) return;
            _theme = next; ApplyTheme();
        });
        return IntPtr.Zero;
    }
    internal void SetTheme(UiTheme? theme)
    {
        _fixedTheme = theme;
        _theme = theme ?? UiTheme.Read();
        ApplyTheme();
    }
    private void ApplyTheme()
    {
        if (_source is not null)
        {
            AcrylicEnabled = WindowMaterial.Apply(Handle, _theme.Dark, _theme.Transparency && !_theme.HighContrast, _theme.TaskbarColor is not null);
            _source.CompositionTarget.BackgroundColor = AcrylicEnabled ? M.Colors.Transparent : _theme.Base;
        }
        _window.Background = AcrylicEnabled ? M.Brushes.Transparent : UiTheme.Brush(_theme.Base);
        _theme.Apply(_window.Resources, AcrylicEnabled);
        foreach (var row in _rows.Values) row.SetTheme(_theme);
        if (_state is not null) UpdateWarningBanner(_state);
        if (_settingsVisible) UpdateOrderList();
        _overview.SetTheme(_theme, render: Visible && !_settingsVisible);
        foreach (var card in _externalRows.Values) card.SetTheme(_theme);
        _theme.Apply(_addMenu.Resources, false); _addMenu.Background = UiTheme.Brush(_theme.Base); _addMenu.Foreground = UiTheme.Brush(_theme.Text);
    }
    public void ShowNearTray()
    {
        _theme = _fixedTheme ?? UiTheme.Read(); ApplyTheme();
        RefreshState();
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        // Move the HWND to the target monitor first, then use its actual DPI for layout.
        WindowMaterial.Position(Handle, screen.Right - 382, screen.Bottom - 510);
        var dpi = WindowMaterial.Dpi(Handle) / 96d;
        _window.Width = Math.Min(382, Math.Max(280, screen.Width / dpi - 24));
        _trayLayout = true;
        _window.MaxHeight = Math.Min(740, Math.Max(1, screen.Height / dpi - 24));
        _window.SizeToContent = W.SizeToContent.Height;
        _window.Show();
        AnchorToTray();
        _window.Activate();
        _ = UpdateHistoryAsync();
    }
    private void AnchorToTray()
    {
        var screen = Screen.FromHandle(Handle).WorkingArea;
        var dpi = WindowMaterial.Dpi(Handle) / 96d;
        var height = _window.ActualHeight;
        var left = Math.Max(screen.Left, screen.Right - (int)Math.Ceiling(_window.Width * dpi) - 12);
        var top = Math.Max(screen.Top, screen.Bottom - (int)Math.Ceiling(height * dpi) - 12);
        WindowMaterial.Position(Handle, left, top);
    }
    public void ApplyState(DashboardState state, DateTimeOffset? at = null)
    {
        if (IsDisposed) return;
        _displayedAt = at ?? DateTimeOffset.UtcNow;
        _state = state; _applying = true;
        try
        {
            var stack = Find<C.StackPanel>("AccountList");
            var names = state.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var key in _rows.Keys.Where(key => !names.Contains(key)).ToArray())
            { var row = _rows[key]; stack.Children.Remove(row); _rows.Remove(key); row.Dispose(); }
            foreach (var profile in state.Profiles)
            {
                if (!_rows.TryGetValue(profile.Name, out var row))
                {
                    row = new AccountRow(_theme);
                    row.ActivateRequested += SwitchAsync; row.RenameRequested += RenameAsync; row.DeleteRequested += DeleteAsync;
                    _rows.Add(profile.Name, row);
                }
                row.Update(profile, _busy, _displayedAt);
            }
            Find<C.StackPanel>("EnrollmentPanel").Visibility = _service.PendingCodexName is null ? W.Visibility.Collapsed : W.Visibility.Visible;
            Find<C.TextBlock>("EnrollmentLabel").Text = "Codex · " + _service.PendingCodexName + "\nCompleta el inicio de sesión en Codex.";
            Find<C.StackPanel>("ClaudeEnrollmentPanel").Visibility = _service.PendingClaudeName is null ? W.Visibility.Collapsed : W.Visibility.Visible;
            Find<C.TextBlock>("ClaudeEnrollmentLabel").Text = "Claude · " + _service.PendingClaudeName + "\nInicia sesión y cierra Claude para terminar de guardar la cuenta.";
            var others = state.OtherAccounts ?? [];
            foreach (var old in _externalRows.Keys.Where(k => !others.Any(a => AccountOrdering.For(a) == k)).ToArray())
            { stack.Children.Remove(_externalRows[old]); _externalRows[old].Dispose(); _externalRows.Remove(old); }
            foreach (var other in others)
            {
                var key = AccountOrdering.For(other);
                if (!_externalRows.TryGetValue(key, out var card))
                {
                    card = new CurrentProviderCard(_theme);
                    card.ActivateRequested += ClaudeSwitchAsync; card.RenameRequested += ClaudeRenameAsync; card.DeleteRequested += ClaudeDeleteAsync;
                    _externalRows[key] = card;
                }
                card.Update(other, _displayedAt); card.SetBusy(_busy);
            }
            var ordered = state.OrderedAccounts;
            for (var position = 0; position < ordered.Count; position++)
            {
                var account = ordered[position];
                // Saved Codex profiles use their own rows; the unsaved current login is drawn like other providers.
                W.UIElement card = _externalRows.TryGetValue(account.Id, out var external) ? external : _rows[account.Name];
                if (stack.Children.IndexOf(card) != position) { stack.Children.Remove(card); stack.Children.Insert(position, card); }
            }
            foreach (var provider in _service.CurrentProviders) _providerToggles[provider.Id].IsChecked = provider.Enabled;
            Find<C.CheckBox>("StrictToggle").IsChecked = state.StrictVerification;
            Find<C.CheckBox>("StartupToggle").IsChecked = _service.StartupShortcutExists();
            UpdateWarningBanner(state);
            UpdateFooter(state);
            if (_settingsVisible) UpdateOrderList();
            Find<C.TextBlock>("SettingsSummary").Text = state.SettingsSummary;
            UpdateViews();
        }
        finally { _applying = false; }
    }
    private void UpdateWarningBanner(DashboardState state)
    {
        var banner = Find<C.Border>("WarningBanner");
        if (state.RecoveryWarning is not null || state.CodexBinaryMissing)
        {
            banner.Visibility = W.Visibility.Visible;
            banner.Background = UiTheme.Brush(_theme.Warning, _theme.HighContrast ? (byte)0 : (byte)22);
            banner.BorderBrush = UiTheme.Brush(_theme.Warning, 110);
            var text = Find<C.TextBlock>("WarningText");
            text.Text = state.RecoveryWarning ?? "Codex no encontrado. Define CODEX_BINARY o desactiva Codex en Ajustes.";
            text.Foreground = UiTheme.Brush(_theme.Warning);
        }
        else banner.Visibility = W.Visibility.Collapsed;
    }
    internal void ShowSettings(bool show)
    {
        if (_trayLayout && show != _settingsVisible)
        {
            if (show)
            {
                var height = _window.ActualHeight;
                _window.SizeToContent = W.SizeToContent.Manual;
                _window.Height = height;
            }
            else _window.SizeToContent = W.SizeToContent.Height;
        }
        _settingsVisible = show;
        if (show) { _overview.ClosePicker(); UpdateOrderList(); }
        UpdateViews();
        if (!show && Visible) _overview.RenderPending();
    }
    private void UpdateFooter(DashboardState state)
    {
        var total = state.Profiles.Count + (state.OtherAccounts?.Count ?? 0);
        Find<C.Grid>("Footer").Visibility = total > 0 || _transientNotice is not null ? W.Visibility.Visible : W.Visibility.Collapsed;
        var fresh = state.Profiles.Count(p => p.Status == "ok") + (state.OtherAccounts?.Count(p => p.IsFreshAt(_displayedAt)) ?? 0);
        Find<C.TextBlock>("FooterLabel").Text = total == 0 ? "Sin cuentas guardadas" : $"{fresh}/{total} {(total == 1 ? "cuenta" : "cuentas")} al día";
        Find<C.TextBlock>("FooterUpdated").Text = _transientNotice ?? state.UpdatedLabel ?? "Sin lecturas recientes";
        _transientNotice = null;
        var now = _displayedAt.ToUnixTimeSeconds();
        var resets = state.Profiles.SelectMany(p => new[] { (p.Name, Window: p.SessionLimitNotApplicable ? null : p.SessionWindow), (p.Name, Window: p.WeeklyWindow) })
            .Concat((state.OtherAccounts ?? []).SelectMany(a => a.Quotas.Select(q => (a.Name, Window: (UsageWindow?)q.Window))))
            .Where(p => p.Window?.ResetsAt > now && p.Window.ResetsAt <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            .OrderBy(p => p.Window!.ResetsAt).ToArray();
        var next = Find<C.TextBlock>("FooterReset");
        next.Text = resets.Length > 0 ? UsagePresentation.Duration(resets[0].Window!.ResetsAt!.Value - now) + " · " + resets[0].Name : "—";
    }
    private void UpdateOrderList()
    {
        var list = Find<C.StackPanel>("OrderList"); list.Children.Clear();
        if (_state is null) return;
        var accounts = _state.OrderedAccounts;
        if (accounts.Count == 0)
        {
            list.Children.Add(new C.TextBlock { Text = "No hay cuentas visibles para ordenar.", FontSize = 10.5, Foreground = UiTheme.Brush(_theme.Muted) });
            return;
        }
        for (var index = 0; index < accounts.Count; index++)
        {
            var account = accounts[index];
            var name = account.Provider == ProviderIds.Codex || account.Name == ProviderIds.Name(account.Provider)
                ? account.Name : ProviderIds.Name(account.Provider) + " · " + account.Name;
            var row = new C.Grid { Margin = new W.Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new C.ColumnDefinition()); row.ColumnDefinitions.Add(new C.ColumnDefinition { Width = W.GridLength.Auto }); row.ColumnDefinitions.Add(new C.ColumnDefinition { Width = W.GridLength.Auto });
            row.Children.Add(new C.TextBlock { Text = name, Margin = new W.Thickness(30, 0, 5, 0), VerticalAlignment = W.VerticalAlignment.Center, TextTrimming = W.TextTrimming.CharacterEllipsis });
            for (var direction = -1; direction <= 1; direction += 2)
            {
                var step = direction;
                var button = new C.Button { Content = direction < 0 ? "\uE70E" : "\uE70D", FontFamily = new M.FontFamily("Segoe Fluent Icons"), FontSize = 10, Width = 28, MinHeight = 26, Padding = new W.Thickness(0), IsEnabled = !_busy && index + direction >= 0 && index + direction < accounts.Count };
                W.Automation.AutomationProperties.SetName(button, (direction < 0 ? "Subir " : "Bajar ") + name);
                button.Click += async (_, _) => await MoveAccountAsync(account.Id, step);
                C.Grid.SetColumn(button, direction < 0 ? 1 : 2); row.Children.Add(button);
            }
            var logo = ProviderIcons.Create(account.Provider, _theme); logo.HorizontalAlignment = W.HorizontalAlignment.Left; row.Children.Add(logo);
            list.Children.Add(row);
        }
    }
    private async Task MoveAccountAsync(string name, int direction)
    {
        if (_busy || _state is null) return;
        var names = _state.OrderedAccounts.Select(p => p.Id).ToArray();
        var index = Array.FindIndex(names, n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        var next = index + direction;
        if (index < 0 || next < 0 || next >= names.Length) return;
        (names[index], names[next]) = (names[next], names[index]);
        await RunAsync(async () => { await _service.SetAccountOrderAsync(names); return "Orden guardado."; });
    }
    private void UpdateViews()
    {
        Find<C.ScrollViewer>("AccountsScroll").Visibility = !_settingsVisible ? W.Visibility.Visible : W.Visibility.Collapsed;
        var empty = _state is not null && _rows.Count == 0 && _externalRows.Count == 0;
        _overview.Visibility = empty && !_overview.HasHistory ? W.Visibility.Collapsed : W.Visibility.Visible;
        Find<C.StackPanel>("EmptyPanel").Visibility = !_settingsVisible && empty && _service.PendingCodexName is null && _service.PendingClaudeName is null
            ? W.Visibility.Visible : W.Visibility.Collapsed;
        Find<C.ScrollViewer>("SettingsScroll").Visibility = _settingsVisible ? W.Visibility.Visible : W.Visibility.Collapsed;
        Find<C.TextBlock>("SectionLabel").Visibility = _settingsVisible ? W.Visibility.Visible : W.Visibility.Collapsed;
        Find<C.Button>("SettingsButton").Content = _settingsVisible ? "\uE72B" : "\uE713";
        W.Automation.AutomationProperties.SetName(Find<C.Button>("SettingsButton"), _settingsVisible ? "Volver" : "Ajustes");
    }
    private void SetBusy(bool busy)
    {
        _busy = busy;
        Find<C.Border>("BusyBar").Visibility = busy ? W.Visibility.Visible : W.Visibility.Collapsed;
        foreach (var name in new[] { "AddButton", "RefreshButton", "EmptyAddButton", "FileModeButton", "StartupToggle", "StrictToggle" }) Find<C.Control>(name).IsEnabled = !busy;
        Find<C.Button>("CancelEnrollmentButton").IsEnabled = !busy;
        Find<C.Button>("CancelClaudeEnrollmentButton").IsEnabled = !busy;
        foreach (var card in _externalRows.Values) card.SetBusy(busy);
        foreach (var toggle in _providerToggles.Values) toggle.IsEnabled = !busy;
        foreach (var row in _rows.Values) row.SetBusy(busy);
        Find<C.StackPanel>("OrderList").IsEnabled = !busy;
    }
    internal void ShowRefreshError()
    {
        if (IsDisposed) return;
        // Reuse the footer; keep the last displayed quotas and allow a manual retry.
        Find<C.Grid>("Footer").Visibility = W.Visibility.Visible;
        Find<C.TextBlock>("FooterLabel").Text = "No se pudo actualizar";
        Find<C.TextBlock>("FooterUpdated").Text = "Pulsa ↻ para reintentar";
    }
    private void ReportRefreshFailure(string operation, Exception ex)
    {
        _service.WriteDiagnostic(operation, ex);
        try { ShowRefreshError(); }
        catch (Exception displayError) { _service.WriteDiagnostic("widget.error-display", displayError); }
    }
    private void RefreshState()
    {
        if (IsDisposed) return;
        try { ApplyState(_service.BuildDashboardState()); }
        catch (Exception ex) { ReportRefreshFailure("widget.apply-state", ex); }
    }
    private async Task RunAsync(Func<Task<string>> action, bool showDialogOnError = true)
    {
        if (_busy || IsDisposed) return;
        Exception? failure = null;
        try
        {
            SetBusy(true);
            var message = await action();
            if (!showDialogOnError && (message.StartsWith("Espera ", StringComparison.Ordinal) || message.Contains("Límite de consultas", StringComparison.Ordinal)))
                _transientNotice = message;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            failure = ex;
            _service.WriteDiagnostic("widget.operation", ex);
            if (showDialogOnError && !IsDisposed)
            {
                try { ShowError(ex.Message); }
                catch (Exception displayError) { ReportRefreshFailure("widget.error-dialog", displayError); }
            }
        }
        finally
        {
            if (!IsDisposed)
            {
                try { SetBusy(false); }
                catch (Exception ex) { ReportRefreshFailure("widget.restore-controls", ex); }
                RefreshState();
                if (failure is not null) ReportRefreshFailure("widget.operation-failed", failure);
            }
        }
    }
    internal async Task RefreshAsync() => await RunAsync(async () =>
    {
        var history = UpdateHistoryAsync();
        try { return await _service.RefreshAllUsageAsync(null, _lifetime.Token); }
        finally { await history; }
    }, showDialogOnError: false);
    private void UpdateHistoryPanels(TokenHistorySnapshot snapshot)
    {
        _overview.Update(snapshot, render: Visible && !_settingsVisible);
        UpdateViews();
    }
    internal void SetHistoryPreview(TokenHistorySnapshot snapshot)
    {
        _overview.Update(snapshot);
        UpdateViews();
    }
    private async Task UpdateHistoryAsync()
    {
        if (_historyReading || IsDisposed) return;
        _historyReading = true;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _historyCancellation = cancellation;
        try
        {
            var snapshot = await _service.RefreshHistoryAsync(cancellation.Token);
            if (!IsDisposed) { UpdateHistoryPanels(snapshot); if (Visible && snapshot.CatchingUp) _historyTimer.Start(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _service.WriteDiagnostic("widget.history", ex);
            try { if (!IsDisposed) UpdateHistoryPanels(_service.History with { Partial = true, Error = "No se pudo leer el historial local." }); }
            catch (Exception displayError) { ReportRefreshFailure("widget.history-error-display", displayError); }
        }
        finally { _historyReading = false; _historyCancellation = null; if (!IsDisposed && Visible && cancellation.IsCancellationRequested) _historyTimer.Start(); }
    }
    private async Task AddAsync(string provider)
    {
        if (_busy) return;
        var name = AskName("Añadir cuenta de " + ProviderIds.Name(provider),
            $"Cierra {ProviderIds.Name(provider)} antes de continuar. Guardaremos tu sesión actual. Después podrás volver a abrir {ProviderIds.Name(provider)} e iniciar sesión con la nueva cuenta.", "Nueva cuenta"); if (name is null) return;
        await RunAsync(async () =>
        {
            if (!_service.CurrentProviders.Single(p => p.Id == provider).Enabled) await _service.SetCurrentProviderEnabledAsync(provider, true);
            var result = await _service.BeginProviderAccountAsync(provider, name);
            UpdateHistoryPanels(_service.History);
            return result ?? "Abre Claude, inicia sesión y ciérralo para terminar el alta.";
        });
    }
    private async Task RenameAsync(string name)
    {
        if (_busy) return;
        var next = AskName("Renombrar cuenta", "Nombre del perfil", name); if (next is null || next == name) return;
        await RunAsync(async () => { await _service.RenameProviderAccountAsync(ProviderIds.Codex, name, next); return "Nombre actualizado."; });
    }
    private async Task DeleteAsync(string name)
    {
        if (_busy || !Confirm("Eliminar perfil", $"Se eliminará «{name}» de AICountsManager y se conservará una copia local. Tu cuenta de OpenAI no se eliminará.", "Eliminar", destructive: true)) return;
        await RunAsync(async () => { await _service.DeleteProviderAccountAsync(ProviderIds.Codex, name); return "Perfil eliminado. Copia local conservada."; });
    }
    private async Task SwitchAsync(string name)
    {
        if (_busy) return;
        var detail = "Codex debe estar cerrado. Se guardará la sesión actual y se activará esta cuenta sin abrir ninguna aplicación.";
        if (!Confirm("Cambiar de cuenta", $"Vas a activar «{name}».\n\n{detail}", "Activar")) return;
        await RunAsync(async () =>
        {
            var result = await _service.ActivateProviderAccountAsync(ProviderIds.Codex, name);
            if (result.Status == AccountActivationStatus.ReauthenticationRequired && Confirm("Inicia sesión de nuevo", "Se ha restablecido el estado anterior. Puedes abrir Codex con esta cuenta para iniciar sesión de nuevo.", "Iniciar sesión")) result = await _service.ActivateProviderAccountAsync(ProviderIds.Codex, name, reauthenticate: true);
            if (result.Status != AccountActivationStatus.Success) throw new InvalidOperationException(result.Message);
            return result.Message;
        });
    }
    private async Task ClaudeSwitchAsync(string id)
    {
        if (_busy || !Confirm("Cambiar cuenta de Claude", "Claude Desktop y sus sesiones de terminal deben estar cerrados. Se conservará la cuenta actual y se activará la seleccionada. Codex no se verá afectado.", "Activar")) return;
        await RunAsync(async () =>
        {
            var result = await _service.ActivateProviderAccountAsync(ProviderIds.Claude, id);
            if (result.Status != AccountActivationStatus.Success) throw new InvalidOperationException(result.Message);
            return result.Message;
        });
    }
    private async Task ClaudeRenameAsync(string id)
    {
        if (_busy) return;
        var current = _state?.OtherAccounts?.FirstOrDefault(a => a.ProfileId == id)?.Name ?? "Claude";
        var name = AskName("Renombrar cuenta de Claude", "Nombre del perfil", current); if (name is null) return;
        await RunAsync(async () => { await _service.RenameProviderAccountAsync(ProviderIds.Claude, id, name); return "Nombre actualizado."; });
    }
    private async Task ClaudeDeleteAsync(string id)
    {
        if (_busy || !Confirm("Eliminar perfil de Claude", "Se retirará este perfil del gestor y se conservará una copia cifrada local. Tu cuenta de Claude no se eliminará.", "Eliminar", destructive: true)) return;
        await RunAsync(async () => { await _service.DeleteProviderAccountAsync(ProviderIds.Claude, id); return "Perfil retirado. Copia local conservada."; });
    }
    private void ShowError(string text)
    {
        if (!IsDisposed) Dialog("No se pudo completar", text, "Cerrar", null, allowCancel: false);
    }
    private string? AskName(string title, string prompt, string initial)
    {
        var input = new C.TextBox { Text = initial, MaxLength = 64 };
        W.Automation.AutomationProperties.SetName(input, prompt);
        return Dialog(title, prompt, "Guardar", input) && !string.IsNullOrWhiteSpace(input.Text) ? input.Text.Trim() : null;
    }
    private bool Confirm(string title, string text, string action, bool destructive = false) =>
        Dialog(title, text, action, null, destructive: destructive);
    private bool Dialog(string title, string text, string action, C.TextBox? input, bool allowCancel = true, bool destructive = false)
    {
        _dialogOpen = true;
        try { return WidgetDialog.Create(_window, _theme, title, text, action, input, allowCancel, destructive).ShowDialog() == true; }
        finally { _dialogOpen = false; }
    }
    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true; _overview.ClosePicker(); _addMenu.IsOpen = false; _addMenu.Items.Clear(); _lifetime.Cancel(); _historyTimer.Stop(); _clock.Stop(); _energySaver?.Dispose(); _source?.RemoveHook(WindowMessage);
        foreach (var card in _externalRows.Values) card.Dispose(); _externalRows.Clear();
        foreach (var row in _rows.Values) row.Dispose(); _rows.Clear(); _window.Close(); _lifetime.Dispose();
    }
}

internal sealed record UiTheme(bool Dark, bool Transparency, bool HighContrast, M.Color? TaskbarColor = null, M.Color? SystemAccent = null)
{
    public M.Color Surface => HighContrast ? W.SystemColors.WindowColor : Dark ? M.Color.FromRgb(29, 30, 32) : M.Color.FromRgb(240, 242, 244);
    public M.Color Base => HighContrast ? Surface : TaskbarColor ?? Surface;
    public M.Color Text => HighContrast ? W.SystemColors.WindowTextColor : Dark ? M.Color.FromRgb(243, 245, 247) : M.Color.FromRgb(28, 32, 37);
    public M.Color Muted => CardText(Dark ? M.Color.FromRgb(173, 182, 190) : M.Color.FromRgb(83, 95, 104));

    // Tint the shell once. Neutral overlays let the same Windows backdrop show through every card.
    private const byte CardOpacity = 10, ActiveOpacity = 17;
    // Windows paints its accented taskbar with 80% SystemAccentColorDark2 over the blurred desktop.
    private byte ShellOpacity => TaskbarColor is null ? (byte)166 : (byte)204;
    private M.Color Overlay => Dark ? M.Colors.White : M.Colors.Black;
    private M.Color RawAccent => SystemAccent ?? M.Color.FromRgb(0, 120, 212);
    internal M.Color AcrylicTint => TaskbarColor ?? Blend(Surface, RawAccent, Dark ? .46 : .26);
    private M.SolidColorBrush OverlayBrush(byte opacity) => HighContrast ? Brush(Surface) : Brush(Overlay, opacity);
    public M.SolidColorBrush CardBrush(bool active = false) => OverlayBrush(active ? ActiveOpacity : CardOpacity);
    private byte OverviewOpacity => Dark ? (byte)12 : CardOpacity;
    public M.SolidColorBrush OverviewBrush => OverlayBrush(OverviewOpacity);
    internal static M.Color Blend(M.Color from, M.Color to, double amount)
    {
        byte Mix(byte start, byte end) => (byte)Math.Round(start + (end - start) * amount);
        return M.Color.FromRgb(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }
    // Popups have no DWM backdrop of their own. Precompose the fill to hide text behind them.
    private M.Color OnPanel(byte opacity)
    {
        if (HighContrast) return Surface;
        // The taskbar tint lets the real desktop through. Assume a mid-tone behind it to keep small text legible.
        var behind = TaskbarColor is null ? Surface : M.Color.FromRgb(128, 128, 128);
        var panel = Transparency ? Blend(behind, AcrylicTint, ShellOpacity / 255d) : Base;
        return Blend(panel, Overlay, opacity / 255d);
    }
    internal M.Color CardOnPanel => OnPanel(CardOpacity);
    internal M.Color OverviewOnPanel => OnPanel(OverviewOpacity);
    internal M.Color CardText(M.Color ink) => HighContrast ? Text : Readable(ink, OnPanel(ActiveOpacity));
    internal M.Color SelectionTint => HighContrast ? W.SystemColors.HighlightColor : Shade(Dark ? .48 : .18);
    private M.Color Shade(double mix) => M.Color.FromRgb((byte)(RawAccent.R * (1 - mix) + (Dark ? 255 : 0) * mix), (byte)(RawAccent.G * (1 - mix) + (Dark ? 255 : 0) * mix), (byte)(RawAccent.B * (1 - mix) + (Dark ? 255 : 0) * mix));
    // Keep the original fills even for extreme accents. Only adjust low-contrast lettering.
    private M.Color Readable(M.Color ink, M.Color background)
    {
        static double Light(M.Color c) => .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB + .05;
        var target = Light(background);
        // Taskbar colors may have a different brightness than the configured app theme.
        var endpoint = Light(M.Colors.White) / target >= target / Light(M.Colors.Black)
            ? M.Colors.White : M.Colors.Black;
        for (var step = 0; step < 20; step++)
        {
            var candidate = step == 0 ? ink : Blend(ink, endpoint, step / 20d);
            var light = Light(candidate);
            if (Math.Max(light, target) >= 4.5 * Math.Min(light, target)) return candidate;
        }
        return endpoint;
    }
    public M.Color Accent => HighContrast ? W.SystemColors.HighlightColor : Readable(SelectionTint, Blend(CardOnPanel, Text, 18 / 255d));
    public M.Color Warning => HighContrast ? Text : Dark ? M.Color.FromRgb(231, 189, 116) : M.Color.FromRgb(144, 88, 18);
    public M.Color Critical => HighContrast ? Text : Dark ? M.Color.FromRgb(242, 118, 114) : M.Color.FromRgb(196, 43, 28);
    public M.Color QuotaColor(QuotaSeverity severity, M.Color normal) => severity switch
    {
        QuotaSeverity.Critical => Critical,
        QuotaSeverity.Warning => Warning,
        _ => normal,
    };
    public static M.SolidColorBrush Brush(M.Color color, byte alpha = 255)
    { var brush = new M.SolidColorBrush(M.Color.FromArgb(alpha, color.R, color.G, color.B)); brush.Freeze(); return brush; }
    public void Apply(W.ResourceDictionary resources, bool acrylic)
    {
        resources["Text"] = Brush(Text); resources["Muted"] = Brush(Muted); resources["Accent"] = Brush(Accent);
        resources["SelectionTint"] = Brush(SelectionTint);
        resources["ToggleKnob"] = HighContrast ? W.SystemColors.HighlightTextBrush : Brush(Dark ? Base : M.Colors.White);
        resources["ShellTint"] = acrylic && !HighContrast ? Brush(AcrylicTint, ShellOpacity) : Brush(Base);
        resources["OverlayBackground"] = Brush(Surface);
        resources["OverlayEdge"] = Brush(HighContrast ? Text : Dark ? M.Color.FromRgb(70, 73, 79) : M.Color.FromRgb(197, 204, 211));
        resources["CardBg"] = CardBrush();
        resources["Line"] = Brush(Text, HighContrast ? (byte)255 : (byte)30);
        resources["Hover"] = Brush(Text, 18); resources["Selected"] = Brush(SelectionTint, 28); resources["ScrollThumb"] = Brush(Text, 55);
    }
    public static UiTheme Read()
    {
        try
        {
            using var settings = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            // Taskbar theme can differ from the apps theme: intentionally use SystemUsesLightTheme.
            var dark = settings?.GetValue("SystemUsesLightTheme") is not int light || light == 0;
            var transparent = settings?.GetValue("EnableTransparency") is int enabled && enabled == 1 && !EnergySaver.IsOn;
            using var colors = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            // Explorer's menu colors are COLORREF (low byte red), not ARGB.
            static M.Color? ReadColor(object? value) => value is int raw
                ? M.Color.FromRgb((byte)raw, (byte)(raw >> 8), (byte)(raw >> 16)) : null;
            var systemAccent = ReadColor(colors?.GetValue("AccentColorMenu")) ?? W.SystemParameters.WindowGlassColor;
            // AccentPalette holds eight RGBA entries. The sixth is SystemAccentColorDark2, the taskbar color.
            static M.Color? ReadTaskbar(object? value) => value is byte[] { Length: >= 24 } palette
                ? M.Color.FromRgb(palette[20], palette[21], palette[22]) : null;
            var tint = dark && settings?.GetValue("ColorPrevalence") is 1
                ? ReadTaskbar(colors?.GetValue("AccentPalette")) ?? ReadColor(colors?.GetValue("StartColorMenu")) : null;
            return new UiTheme(dark, transparent, W.SystemParameters.HighContrast, tint, systemAccent);
        }
        catch { return new UiTheme(true, false, W.SystemParameters.HighContrast); }
    }
}

internal static class WindowMaterial
{
    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins margins);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] private struct AccentPolicy { public int State, Flags; public uint Color; public int Animation; }
    [StructLayout(LayoutKind.Sequential)] private struct CompositionData { public int Attribute; public IntPtr Data; public int Size; }
    [DllImport("user32.dll")] private static extern int SetWindowCompositionAttribute(IntPtr h, ref CompositionData data);
    // DWM's own acrylic always adds gray. This blur is neutral, so WPF can apply the taskbar tint on top.
    private static bool Blur(IntPtr h, bool enabled)
    {
        var policy = new AccentPolicy { State = enabled ? 4 : 0, Color = enabled ? 0x01000000u : 0 };
        var pin = GCHandle.Alloc(policy, GCHandleType.Pinned);
        try
        {
            var data = new CompositionData { Attribute = 19, Data = pin.AddrOfPinnedObject(), Size = Marshal.SizeOf<AccentPolicy>() };
            return SetWindowCompositionAttribute(h, ref data) != 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        finally { pin.Free(); }
    }
    public static uint Dpi(IntPtr h) { try { return Math.Max(96, GetDpiForWindow(h)); } catch (EntryPointNotFoundException) { return 96; } }
    public static void Position(IntPtr h, int x, int y) => SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
    internal static int? ReadBackdrop(IntPtr window)
    {
        try { return DwmGetWindowAttribute(window, 38, out var material, sizeof(int)) == 0 ? material : null; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }
    public static bool Apply(IntPtr h, bool dark, bool transparency, bool taskbarTint = false)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;
        try
        {
            var d = dark ? 1 : 0; var corners = 2;
            DwmSetWindowAttribute(h, 20, ref d, 4); DwmSetWindowAttribute(h, 33, ref corners, 4);
            // Windows owns the rounded outline. Suppress its default gray border.
            var borderColor = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
            DwmSetWindowAttribute(h, 34, ref borderColor, 4);
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)) return false;
            var blur = Blur(h, transparency && taskbarTint) && transparency && taskbarTint;
            var backdrop = transparency && !blur ? 3 : 1; // DWMSBT_TRANSIENTWINDOW / DWMSBT_NONE
            var ok = DwmSetWindowAttribute(h, 38, ref backdrop, 4) == 0;
            var margins = ok && transparency ? new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 } : new Margins();
            if (DwmExtendFrameIntoClientArea(h, ref margins) == 0 && ok && transparency && ReadBackdrop(h) == backdrop) return true;
            if (blur) Blur(h, false);
            backdrop = 1; DwmSetWindowAttribute(h, 38, ref backdrop, 4);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return false;
    }
}

// Windows menus turn solid while energy saver is on. Follow the same system notifications, without polling.
internal sealed class EnergySaver : IDisposable
{
    internal const int PowerBroadcast = 0x0218, SettingChange = 0x8013;
    // Windows 11 24H2 renamed battery saver to energy saver and added a second setting. Either one counts.
    internal static readonly Guid BatterySaver = new("e00958c0-c213-4ace-ac77-fecced2eeea5"), Energy = new("550e8400-e29b-41d4-a716-446655440000");
    [StructLayout(LayoutKind.Sequential)] private struct PowerStatus { public byte Line, Battery, Percent, Saver; public int Life, FullLife; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr window, ref Guid setting, int flags);
    [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
    private static volatile bool _battery = GetSystemPowerStatus(out var status) && status.Saver == 1, _energy;
    private readonly IntPtr[] _registrations;
    public static bool IsOn => _battery || _energy;
    public EnergySaver(IntPtr window) => _registrations = [Register(window, BatterySaver), Register(window, Energy)];
    private static IntPtr Register(IntPtr window, Guid setting) => RegisterPowerSettingNotification(window, ref setting, 0);
    // Windows also sends the current value right after registering. The pointer is only valid during the message.
    public static bool Changed(int message, IntPtr w, IntPtr l)
    {
        if (message != PowerBroadcast || w != SettingChange || l == IntPtr.Zero || Marshal.ReadInt32(l, 16) < 4) return false;
        var setting = Marshal.PtrToStructure<Guid>(l); var before = IsOn; var on = Marshal.ReadInt32(l, 20) != 0;
        if (setting == BatterySaver) _battery = on; else if (setting == Energy) _energy = on; else return false;
        return before != IsOn;
    }
    public void Dispose() { foreach (var handle in _registrations) if (handle != IntPtr.Zero) UnregisterPowerSettingNotification(handle); }
}
