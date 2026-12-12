using System.Text.Json;

namespace AICountsManager;

internal abstract record QuotaRequest;
internal sealed record CodexQuotaRequest(AuthSnapshot Auth, string ConfigPath) : QuotaRequest;
internal sealed record CurrentQuotaRequest : QuotaRequest;
internal interface IQuotaProvider
{
    string Id { get; }
    bool AcceptsSavedCredentials { get; }
    bool DefaultEnabled => true;
    Task<ProviderUsage> ReadAsync(QuotaRequest request, CancellationToken token);
}
internal static class QuotaQuery
{
    // Shared deadline and cancellation. Credentials and parsing remain inside each provider.
    public static async Task<ProviderUsage> ReadAsync(IQuotaProvider provider, QuotaRequest request, CancellationToken token)
    {
        if (provider.Id == ProviderIds.Codex ? request is not CodexQuotaRequest : request is not CurrentQuotaRequest || provider.AcceptsSavedCredentials)
            throw new InvalidOperationException("Solicitud incompatible con el adaptador de cuotas.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        try { return await provider.ReadAsync(request, deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or System.Net.Sockets.SocketException or HttpIOException or OperationCanceledException or TimeoutException)
        {
            return ProviderUsage.Unavailable(provider.Id, QuotaFailure.FromException(ex)) with
            { HttpStatus = ex is HttpRequestException { StatusCode: { } status } ? (int)status : null };
        }
    }
}
internal sealed class CodexQuotaProvider(IUsageClient client) : IQuotaProvider
{
    public string Id => ProviderIds.Codex;
    public bool AcceptsSavedCredentials => true;
    public async Task<ProviderUsage> ReadAsync(QuotaRequest request, CancellationToken token)
    {
        if (request is not CodexQuotaRequest codex) throw new ArgumentException("Solicitud de proveedor incorrecta.");
        var u = await client.ReadAsync(codex.Auth, codex.ConfigPath, token).ConfigureAwait(false);
        return new(Id, codex.Auth.Identity.Fingerprint, "Codex", u.Email, u.PlanType, u.CheckedAt, u.Status, u.Error,
            [new("session", "Codex", "Sesión · 5 h", u.Session.UsedPercent, u.Session.WindowDurationMins, u.Session.ResetsAt),
             new("weekly", "Codex", "Semanal", u.Weekly.UsedPercent, u.Weekly.WindowDurationMins, u.Weekly.ResetsAt)],
            u.HttpStatus, u.RetryAfterSeconds, u.SessionLimitNotApplicable, Resets: u.Resets);
    }
    public static UsageRecord Legacy(ProviderUsage reading) => new()
    {
        CheckedAt = reading.CheckedAt, Status = reading.Status, Error = reading.Error, Email = reading.Email,
        PlanType = reading.Plan, HttpStatus = reading.HttpStatus, RetryAfterSeconds = reading.RetryAfterSeconds,
        SessionLimitNotApplicable = reading.SessionLimitNotApplicable,
        Resets = reading.Resets,
        Session = reading.Quotas.FirstOrDefault(q => q.Id == "session")?.Window ?? new(null, null, null),
        Weekly = reading.Quotas.FirstOrDefault(q => q.Id == "weekly")?.Window ?? new(null, null, null)
    };
    public static ProviderUsage FromProfile(ProfileState p) => new(ProviderIds.Codex, p.Name, p.Name, p.Email,
        AccountPlan.Label(p.PlanType), p.Status == "ok" ? DateTimeOffset.UtcNow.ToString("O") : null, p.Status, p.Error,
        [new("weekly", "Codex", "Semanal", p.WeeklyUsedPercent, 10080, p.WeeklyWindow?.ResetsAt)], Resets: p.Resets);
}

// Only numeric snapshots and account display metadata are persisted, never authentication material.
internal static class ProviderPreferences
{
    internal static (bool Enabled, string? Warning) Read(string path, string id, bool initial)
    {
        try
        {
            if (Directory.Exists(path)) throw new InvalidDataException("La configuración debe ser un archivo.");
            if (new FileInfo(path).Length > 128 * 1024) throw new InvalidDataException("Preferencias demasiado grandes.");
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            bool? enabled = null;
            foreach (var item in json.RootElement.EnumerateObject())
            {
                if (!item.NameEquals(id)) continue;
                if (enabled is not null) throw new InvalidDataException("Preferencia duplicada.");
                enabled = item.Value.GetBoolean();
            }
            if (enabled is null) throw new InvalidDataException("Falta la preferencia del proveedor.");
            return (enabled.Value, null);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return (initial, null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or InvalidDataException)
        {
            return (false, $"No se puede leer {Path.GetFileName(path)}. {ProviderIds.Name(id)} está en pausa. Revisa el archivo y reinicia el gestor.");
        }
    }
}

internal sealed class CurrentProviderStore
{
    private readonly IQuotaProvider? _provider;
    private readonly string _cache, _config;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ProviderUsage? _snapshot;
    private readonly object _stateLock = new();
    private DateTimeOffset _next;
    private DateTimeOffset _retryAfter;
    private volatile bool _enabled;
    private int _generation;
    public string Id => _provider?.Id ?? ProviderIds.Antigravity;
    public bool Available => _provider is not null;
    public bool Enabled => _enabled;
    internal string? ConfigurationWarning { get; }
    public ProviderUsage? Snapshot => _enabled ? Volatile.Read(ref _snapshot) : null;
    public CurrentProviderStore(AppPaths paths, IQuotaProvider? provider)
    {
        _provider = provider;
        if (!System.Text.RegularExpressions.Regex.IsMatch(Id, "^[a-z0-9-]{1,40}$")) throw new ArgumentException("Identificador de proveedor no válido.");
        _cache = Path.Combine(paths.AppHome, "cache", "provider-" + Id + ".json");
        _config = Path.Combine(paths.AppHome, "config", "provider-" + Id + ".json");
        if (provider is null) return;
        var preferences = ProviderPreferences.Read(_config, Id, provider.DefaultEnabled);
        ConfigurationWarning = preferences.Warning;
        _enabled = preferences.Enabled;
        try
        {
            if (_enabled && File.Exists(_cache) && new FileInfo(_cache).Length <= 128 * 1024)
            {
                using var document = JsonDocument.Parse(File.ReadAllText(_cache));
                var saved = ProviderUsage.ReadCache(document.RootElement);
                if (saved?.Provider == Id)
                    _snapshot = saved with { Status = "stale", Error = "Última lectura · comprobando sesión actual" };
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
    }
    public void SetEnabled(bool enabled)
    {
        lock (_stateLock)
        {
            if (ConfigurationWarning is { } warning) throw new InvalidOperationException(warning);
            if (_enabled == enabled) return;
            AtomicFile.WriteText(_config, JsonSerializer.Serialize(new Dictionary<string, bool> { [Id] = enabled }));
            _generation++;
            _enabled = enabled && Available;
            if (!enabled) { _snapshot = null; if (File.Exists(_cache)) File.Delete(_cache); }
            _next = DateTimeOffset.MinValue;
        }
    }
    public async Task RefreshAsync(CancellationToken token)
    {
        if (!_enabled || _provider is null || !await _gate.WaitAsync(0, token).ConfigureAwait(false)) return;
        try
        {
            int generation;
            lock (_stateLock)
            {
                if (!_enabled || DateTimeOffset.UtcNow < _next || DateTimeOffset.UtcNow < _retryAfter) return;
                generation = _generation;
            }
            ProviderUsage result;
            try { result = await QuotaQuery.ReadAsync(_provider, new CurrentQuotaRequest(), token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex) { result = ProviderUsage.Unavailable(_provider.Id, QuotaFailure.FromException(ex)); }
            token.ThrowIfCancellationRequested();
            lock (_stateLock)
            {
                // Commit atomically with respect to disabling, including the on-disk cache.
                if (result.HttpStatus == 429)
                    _retryAfter = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(result.RetryAfterSeconds ?? 60, 60, 86400));
                if (!_enabled || generation != _generation) return;
                if (result.Identity is not null && _snapshot is { } previous && result.Identity == previous.Identity)
                {
                    if (result.Status == "error")
                        result = previous with { Status = "error", Error = result.Error, HttpStatus = result.HttpStatus,
                            RetryAfterSeconds = result.RetryAfterSeconds, Resets = previous.Resets?.Stale() };
                    else if (result.Status == "ok")
                        result = result with { Resets = ResetInventory.Merge(result.Resets, previous.Resets) };
                }
                Volatile.Write(ref _snapshot, result);
                _next = DateTimeOffset.UtcNow.AddSeconds(15);
                AtomicFile.WriteText(_cache, JsonSerializer.Serialize(result));
            }
        }
        finally { _gate.Release(); }
    }
}


internal sealed class CurrentProviderRegistry
{
    private readonly Dictionary<string, CurrentProviderStore> _stores;
    private readonly AppDiagnostics _diagnostics;
    public CurrentProviderRegistry(AppPaths paths, IEnumerable<IQuotaProvider> providers)
    {
        _diagnostics = new AppDiagnostics(paths.LogsDir);
        var adapters = providers.ToArray();
        if (adapters.Any(p => p.Id == ProviderIds.Codex || p.AcceptsSavedCredentials))
            throw new ArgumentException("Los proveedores externos solo pueden consultar la sesión actual.");
        _stores = adapters.ToDictionary(p => p.Id, p => new CurrentProviderStore(paths, p));
    }
    internal IEnumerable<CurrentProviderStore> Stores => _stores.Values;
    public IReadOnlyList<CurrentProviderSetting> Settings => _stores.Values.Select(s => new CurrentProviderSetting(s.Id, ProviderIds.Name(s.Id), s.Enabled)).ToArray();
    public bool IsEnabled(string id) => _stores.TryGetValue(id, out var store) && store.Enabled;
    public IReadOnlyList<ProviderUsage> Accounts => _stores.Values.Where(s => s.Enabled)
        .Select(s => s.Snapshot ?? ProviderUsage.Unavailable(s.Id, "Pendiente de consultar la sesión actual")).ToArray();
    public async Task SetEnabledAsync(string id, bool enabled, CancellationToken token)
    {
        if (!_stores.TryGetValue(id, out var store)) return;
        store.SetEnabled(enabled);
        if (enabled) await RefreshOneAsync(store, token).ConfigureAwait(false);
    }
    public async Task RefreshAsync(CancellationToken token)
    {
        foreach (var batch in _stores.Values.Where(s => s.Enabled).Chunk(2))
            await Task.WhenAll(batch.Select(s => RefreshOneAsync(s, token))).ConfigureAwait(false);
    }
    internal async Task RefreshOneAsync(CurrentProviderStore store, CancellationToken token)
    {
        try { await store.RefreshAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { _diagnostics.Write("provider.refresh." + store.Id, ex); }
    }
}
