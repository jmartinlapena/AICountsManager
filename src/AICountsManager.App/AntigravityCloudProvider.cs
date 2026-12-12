using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace AICountsManager;

internal sealed record AntigravityCredential(string Fingerprint, string Access, string Refresh, DateTimeOffset Expiry, string Email, string Name, string? AuthMethod = null);
internal interface IAntigravityCredentials { AntigravityCredential? Read(); }
internal sealed class WindowsAntigravityCredentials : IAntigravityCredentials
{
    public AntigravityCredential? Read()
    {
        if (!CredRead("gemini:antigravity", 1, 0, out var pointer)) return null;
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            if (credential.Size is 0 or > 65536) return null;
            var bytes = new byte[credential.Size]; Marshal.Copy(credential.Blob, bytes, 0, bytes.Length);
            return Parse(bytes);
        }
        finally { CredFree(pointer); }
    }
    internal static AntigravityCredential? Parse(byte[] bytes)
    {
        if (bytes.Length is 0 or > 65536) return null;
        try
        {
            var text = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
            if (text.StartsWith("go-keyring-base64:")) text = Encoding.UTF8.GetString(Convert.FromBase64String(text[18..]));
            var root = JsonNode.Parse(text); var token = root?["token"];
            JsonNode? claims = null;
            if (root?["id_token"]?.GetValue<string>() is { Length: > 0 } idToken)
            {
                var id = idToken.Split('.');
                if (id.Length != 3) return null;
                var encoded = id[1].Replace('-', '+').Replace('_', '/');
                claims = JsonNode.Parse(Convert.FromBase64String(encoded.PadRight((encoded.Length + 3) / 4 * 4, '=')));
            }
            // Recent Antigravity versions store the identity email instead of the ID token.
            var storedEmail = root?["id_token_email"]?.GetValue<string>();
            var claimsEmail = claims?["email"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(storedEmail) && !string.IsNullOrWhiteSpace(claimsEmail)
                && !string.Equals(storedEmail, claimsEmail, StringComparison.OrdinalIgnoreCase)) return null;
            var email = string.IsNullOrWhiteSpace(claimsEmail) ? storedEmail : claimsEmail;
            if (string.IsNullOrWhiteSpace(email)) return null;
            DateTimeOffset.TryParse(token?["expiry"]?.GetValue<string>(), out var expiry);
            return new(AuthHash.Bytes(bytes), token?["access_token"]?.GetValue<string>() ?? "", token?["refresh_token"]?.GetValue<string>() ?? "", expiry, email, claims?["name"]?.GetValue<string>() ?? "Antigravity", root?["auth_method"]?.GetValue<string>());
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException or InvalidOperationException) { return null; }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type; public IntPtr Target, Comment; public long LastWritten; public uint Size;
        public IntPtr Blob; public uint Persist, Count; public IntPtr Attributes, Alias, User;
    }
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr credential);
}

// The installed-app OAuth client is public and ships with Antigravity. User tokens stay
// in memory; this adapter never writes Windows credentials or changes the active account.
internal sealed class AntigravityCloudProvider(IAntigravityCredentials credentials, HttpClient http, IQuotaProvider? localFallback = null, Func<bool>? hasRichLocalClient = null) : IQuotaProvider
{
    public string Id => ProviderIds.Antigravity;
    public bool AcceptsSavedCredentials => false;
    // Cloud Code selects the Hub quota catalog from the full client identifier.
    private static readonly string HubUserAgent = "antigravity/hub/2.25.0 windows/"
        + (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "amd64");
    private string? _fingerprint, _access, _plan;
    private DateTimeOffset _expiry;
    private readonly SemaphoreSlim _gate = new(1);
    internal static IQuotaProvider Create() => new AntigravityCloudProvider(new WindowsAntigravityCredentials(),
        new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10) },
        new AntigravityQuotaProvider(new WindowsAntigravityConnection()), HasStandaloneClient);
    private static bool HasStandaloneClient()
    {
        var processes = System.Diagnostics.Process.GetProcessesByName("language_server");
        try { return processes.Length > 0; }
        finally { foreach (var process in processes) process.Dispose(); }
    }
    public async Task<ProviderUsage> ReadAsync(QuotaRequest request, CancellationToken token)
    {
        if (request is not CurrentQuotaRequest) throw new ArgumentException("Antigravity solo consulta la sesión actual.");
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var credential = credentials.Read();
            if (credential is null)
            {
                _fingerprint = _access = _plan = null;
                return localFallback is null ? Missing("Inicia sesión en Antigravity una vez para habilitar la consulta directa.") : await localFallback.ReadAsync(request, token).ConfigureAwait(false);
            }
            var identity = AuthHash.Bytes(Encoding.UTF8.GetBytes(credential.Email.ToLowerInvariant()));
            ProviderUsage Failure(string message, int? status = null, int? retry = null)
            {
                var sameAccount = credentials.Read()?.Fingerprint == credential.Fingerprint;
                return Missing(message) with { Identity = sameAccount ? identity : null,
                    HttpStatus = status, RetryAfterSeconds = retry };
            }
            if (_fingerprint != credential.Fingerprint)
            { _fingerprint = credential.Fingerprint; _access = credential.Access; _expiry = credential.Expiry; _plan = null; }
            try
            {
                var refreshed = false;
                if (string.IsNullOrEmpty(_access) || _expiry <= DateTimeOffset.UtcNow.AddSeconds(30))
                { await Refresh(credential, token).ConfigureAwait(false); refreshed = true; }
                var quotas = await ReadQuotas(credential.AuthMethod, token).ConfigureAwait(false);
                if (quotas.Status is 401 or 403 && !refreshed)
                { await Refresh(credential, token).ConfigureAwait(false); quotas = await ReadQuotas(credential.AuthMethod, token).ConfigureAwait(false); }
                if (quotas.Status == 429) return Failure(QuotaFailure.Limited, 429, quotas.RetryAfter ?? 60);
                if (quotas.Values is null) return Failure(QuotaFailure.FromStatus(quotas.Status), quotas.Status);
                var windows = quotas.Values;
                if (localFallback is not null && (windows.Count <= AntigravityQuotaProvider.Specs.Length || windows.Any(q => q.UsedPercent is null))
                    && (hasRichLocalClient?.Invoke() ?? true))
                {
                    using var localDeadline = CancellationTokenSource.CreateLinkedTokenSource(token); localDeadline.CancelAfter(TimeSpan.FromSeconds(2));
                    try
                    {
                        var local = await localFallback.ReadAsync(request, localDeadline.Token).ConfigureAwait(false);
                        if (local.Status == "ok" && string.Equals(local.Email, credential.Email, StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var quota in local.Quotas.Where(q => q.UsedPercent.HasValue))
                            {
                                var i = windows.FindIndex(q => q.Id == quota.Id);
                                if (i < 0) windows.Add(quota);
                                else if (windows[i].UsedPercent is null) windows[i] = quota;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested) { }
                }
                var hasQuota = windows.Any(q => q.UsedPercent.HasValue);
                if (hasQuota && _plan is null)
                {
                    try
                    {
                        using var planDeadline = CancellationTokenSource.CreateLinkedTokenSource(token); planDeadline.CancelAfter(TimeSpan.FromSeconds(2));
                        var plan = await Post("https://cloudcode-pa.googleapis.com/v1internal:loadCodeAssist", new StringContent("{\"metadata\":{\"ideType\":\"ANTIGRAVITY\",\"platform\":\"PLATFORM_UNSPECIFIED\",\"pluginType\":\"GEMINI\"}}", Encoding.UTF8, "application/json"), true, planDeadline.Token).ConfigureAwait(false);
                        _plan = Text(plan.Json?["paidTier"]?["name"]) ?? Text(plan.Json?["currentTier"]?["name"]);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or IOException or System.Text.Json.JsonException || ex is OperationCanceledException && !token.IsCancellationRequested) { }
                }
                if (credentials.Read()?.Fingerprint != credential.Fingerprint)
                { _fingerprint = _access = _plan = null; return Missing("La sesión de Antigravity cambió durante la consulta. Actualiza de nuevo."); }
                return new(Id, identity, credential.Name, credential.Email,
                    _plan, hasQuota ? DateTimeOffset.UtcNow.ToString("O") : null, hasQuota ? "ok" : "error",
                    hasQuota ? null : "Google no ha devuelto cuotas de Antigravity para esta cuenta.", windows);
            }
            catch (CloudAuthException) { return Failure(QuotaFailure.Authentication, 401); }
            catch (CloudRateLimitException ex) { return Failure(QuotaFailure.Limited, 429, ex.Seconds); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Failure(QuotaFailure.Timeout); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or System.Text.Json.JsonException or InvalidOperationException)
            { return Failure(QuotaFailure.FromException(ex), ex is HttpRequestException { StatusCode: { } status } ? (int)status : null); }
        }
        finally { _gate.Release(); }
    }
    private ProviderUsage Missing(string message) => ProviderUsage.Unavailable(Id, message);
    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) && text.Length <= 160 ? text : null;
    private async Task Refresh(AntigravityCredential credential, CancellationToken token)
    {
        if (string.IsNullOrEmpty(credential.Refresh)) throw new CloudAuthException();
        var response = await Post("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = "1071006060591-tmhssin2h21lcre235vtolojh4g403ep.apps.googleusercontent.com",
            ["client_secret"] = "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", ["grant_type"] = "refresh_token", ["refresh_token"] = credential.Refresh
        }), false, token).ConfigureAwait(false);
        if (response.Status == 429) throw new CloudRateLimitException(response.RetryAfter ?? 60);
        if (response.Status is >= 400 and < 500 && response.Status is not (408 or 429)) throw new CloudAuthException();
        if (response.Status != 200) throw new HttpRequestException("OAuth service refused the request.", null, (System.Net.HttpStatusCode)response.Status);
        if (response.Json?["access_token"] is not JsonValue access || !access.TryGetValue<string>(out var value) || string.IsNullOrEmpty(value)) throw new System.Text.Json.JsonException();
        _access = value;
        var lifetime = response.Json?["expires_in"] is JsonValue seconds && seconds.TryGetValue<int>(out var n) ? Math.Clamp(n, 1, 86400) : 3600;
        _expiry = DateTimeOffset.UtcNow.AddSeconds(lifetime);
    }
    internal static IReadOnlyList<string> QuotaHosts(string? authMethod) =>
        authMethod?.ToLowerInvariant() is "business" or "enterprise" or "gcp" or "oauth-business"
            ? ["cloudcode-pa.googleapis.com", "daily-cloudcode-pa.googleapis.com"]
            : ["daily-cloudcode-pa.googleapis.com", "cloudcode-pa.googleapis.com"];

    private async Task<(int Status, List<ProviderQuota>? Values, int? RetryAfter)> ReadQuotas(string? authMethod, CancellationToken token)
    {
        var emptySummary = false;
        int? refusal = null;
        int? failureStatus = null;
        Exception? transportFailure = null;
        foreach (var host in QuotaHosts(authMethod))
        {
            (int Status, JsonNode? Json, int? RetryAfter) response;
            try { response = await Post("https://" + host + "/v1internal:retrieveUserQuotaSummary", new StringContent("{}", Encoding.UTF8, "application/json"), true, token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or System.Text.Json.JsonException
                || ex is OperationCanceledException && !token.IsCancellationRequested) { transportFailure = ex; continue; }
            // A token may be valid only on its metered deployment. A 429 still stops the batch.
            if (response.Status == 429) return (429, null, response.RetryAfter);
            if (response.Status is 401 or 403) { refusal ??= response.Status; continue; }
            if (response.Status != 200) { failureStatus ??= response.Status; continue; }
            var parsed = AntigravityQuotaProvider.ParseSummary(response.Json);
            // The other deployment may return full balances with resets relative to request time.
            // Keep each usable summary intact, including genuinely absent or shared windows.
            if (parsed is not null) return (200, parsed, null);
            emptySummary = true;
        }
        if (emptySummary) return (200, AntigravityQuotaProvider.EmptyQuotas(), null);
        if (refusal is null && failureStatus is null && transportFailure is not null) throw transportFailure;
        return (refusal ?? failureStatus ?? 503, null, null);
    }
    private async Task<(int Status, JsonNode? Json, int? RetryAfter)> Post(string url, HttpContent content, bool bearer, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        if (bearer)
        {
            request.Headers.Authorization = new("Bearer", _access);
            // The Hub product has two slashes, which the typed .NET UserAgent parser rejects.
            request.Headers.TryAddWithoutValidation("User-Agent", HubUserAgent);
        }
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return ((int)response.StatusCode, null, ProviderHttp.RetrySeconds(response));
        if (response.Content.Headers.ContentLength > 1048576) throw new IOException();
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream(); var chunk = new byte[8192]; int count;
        while ((count = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
        { if (buffer.Length + count > 1048576) throw new IOException(); buffer.Write(chunk, 0, count); }
        return ((int)response.StatusCode, JsonNode.Parse(buffer.ToArray()), null);
    }
    private sealed class CloudAuthException : Exception;
    private sealed class CloudRateLimitException(int seconds) : Exception { public int Seconds { get; } = seconds; }
}


