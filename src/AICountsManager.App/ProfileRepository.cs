using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AICountsManager;

internal sealed record ProfileAuthMatch(string Name, ProfileMeta Meta, AuthSnapshot Snapshot);

internal sealed class ProfileRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly AppPaths _paths;
    private readonly Action<string, Exception?> _log;

    public ProfileRepository(AppPaths paths, Action<string, Exception?> log)
    {
        _paths = paths;
        _log = log;
    }

    public IReadOnlyList<ProfileMeta> ListProfiles()
    {
        Directory.CreateDirectory(_paths.AccountsDir);
        var config = LoadAppConfig();
        var order = config.ProfileOrder ?? [];
        return Directory.GetDirectories(_paths.AccountsDir)
            .Where(directory => NormalizeProfileNameOrNull(Path.GetFileName(directory)) is not null
                && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0)
            .Select(directory => LoadMeta(Path.GetFileName(directory)!))
            .OrderBy(profile =>
            {
                if (order.Count == 0) return string.Equals(profile.Name, config.ActiveProfile, StringComparison.OrdinalIgnoreCase) ? -1 : 0;
                for (var i = 0; i < order.Count; i++) if (string.Equals(order[i], profile.Name, StringComparison.OrdinalIgnoreCase)) return i;
                return int.MaxValue;
            })
            .ThenBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<ProfileAuthMatch?> FindByIdentityAsync(
        AuthSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        var matches = new List<ProfileAuthMatch>();
        foreach (var profile in ListProfiles())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var authPath = GetProfileAuthPath(profile.Name);
            if (!File.Exists(authPath))
            {
                continue;
            }

            try
            {
                var stored = await StableAuthFile.ReadAsync(authPath, cancellationToken: cancellationToken);
                if (snapshot.Identity.Matches(stored.Identity))
                {
                    matches.Add(new ProfileAuthMatch(profile.Name, profile, stored));
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                _log("Perfil omitido porque auth.json no es válido.", ex);
            }
        }

        if (matches.Count == 0)
        {
            return null;
        }

        var configured = LoadAppConfig().ActiveProfile;
        var configuredMatch = matches.FirstOrDefault(match =>
            string.Equals(match.Name, configured, StringComparison.OrdinalIgnoreCase));
        return configuredMatch
            ?? matches.OrderByDescending(match => match.Snapshot.GenerationTime).First();
    }

    public async Task<AuthSnapshot> LoadProfileSnapshotAsync(
        string profileName,
        CancellationToken cancellationToken = default)
    {
        profileName = SanitizeProfileName(profileName);
        var path = GetProfileAuthPath(profileName);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"El perfil '{profileName}' no contiene auth.json.");
        }
        return await StableAuthFile.ReadAsync(path, cancellationToken: cancellationToken);
    }

    public async Task<bool> SaveIfNewerAsync(
        string profileName,
        AuthSnapshot incoming,
        CancellationToken cancellationToken = default)
    {
        profileName = SanitizeProfileName(profileName);
        var path = GetProfileAuthPath(profileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        if (File.Exists(path))
        {
            var stored = await StableAuthFile.ReadAsync(path, cancellationToken: cancellationToken);
            if (!incoming.Identity.Matches(stored.Identity))
            {
                throw new InvalidOperationException(
                    $"La identidad activa no coincide con el perfil '{profileName}'. No se ha sobrescrito.");
            }
            if (string.Equals(incoming.CredentialFingerprint, stored.CredentialFingerprint, StringComparison.Ordinal))
            {
                return false;
            }

            var comparison = incoming.CompareGenerationTo(stored);
            if (comparison < 0)
            {
                _log(
                    "Se rechazó una generación anterior.",
                    null);
                return false;
            }
            if (comparison == 0)
            {
                if (!incoming.GenerationTime.HasValue && !stored.GenerationTime.HasValue)
                {
                    _log(
                        "Se rechazó una generación sin marca temporal.",
                        null);
                    return false;
                }

                // The live auth.json is authoritative when its generation time
                // is equal: OAuth rotations can occur within the same timestamp
                // precision. Only a strictly older generation is a downgrade.
            }
        }

        AtomicFile.WriteBytes(path, incoming.Bytes);
        var verified = await StableAuthFile.ReadAsync(path, cancellationToken: cancellationToken);
        if (!string.Equals(verified.ContentFingerprint, incoming.ContentFingerprint, StringComparison.Ordinal)
            || !verified.Identity.Matches(incoming.Identity))
        {
            throw new IOException($"No se pudo verificar el auth.json guardado para '{profileName}'.");
        }

        UpdateMetaFromSnapshot(profileName, incoming, preserveCreatedAt: true);
        return true;
    }

    public void AddOrUpdateFromSnapshot(string profileName, AuthSnapshot snapshot)
    {
        profileName = SanitizeProfileName(profileName);
        var path = GetProfileAuthPath(profileName);
        if (File.Exists(path))
        {
            var stored = AuthSnapshot.Parse(File.ReadAllBytes(path), path);
            if (!snapshot.Identity.Matches(stored.Identity))
            {
                throw new InvalidOperationException(
                    $"El nombre '{profileName}' ya pertenece a otra identidad. No se ha sobrescrito.");
            }
            if (snapshot.CompareGenerationTo(stored) < 0)
            {
                throw new InvalidOperationException(
                    $"El perfil '{profileName}' contiene una generacion mas reciente.");
            }
            if (string.Equals(snapshot.CredentialFingerprint, stored.CredentialFingerprint, StringComparison.Ordinal))
            {
                SaveAppConfig(LoadAppConfig() with
                {
                    ActiveProfile = profileName,
                    LastUpdatedAt = UtcNow(),
                });
                return;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteBytes(path, snapshot.Bytes);
        UpdateMetaFromSnapshot(profileName, snapshot, preserveCreatedAt: true);
        SaveAppConfig(LoadAppConfig() with
        {
            ActiveProfile = profileName,
            LastUpdatedAt = UtcNow(),
        });
    }

    public void Rename(string currentName, string newName)
    {
        currentName = SanitizeProfileName(currentName);
        newName = SanitizeProfileName(newName);
        var currentDirectory = GetProfileDir(currentName);
        var newDirectory = GetProfileDir(newName);
        if (!Directory.Exists(currentDirectory))
        {
            throw new InvalidOperationException("El perfil no existe.");
        }
        if (Directory.Exists(newDirectory))
        {
            throw new InvalidOperationException("Ya existe un perfil con ese nombre.");
        }

        Directory.Move(currentDirectory, newDirectory);
        SaveMeta(newName, LoadMeta(newName) with { Name = newName, UpdatedAt = UtcNow() });
        var appConfig = LoadAppConfig();
        SaveAppConfig(appConfig with
        {
            ActiveProfile = string.Equals(appConfig.ActiveProfile, currentName, StringComparison.OrdinalIgnoreCase) ? newName : appConfig.ActiveProfile,
            ProfileOrder = appConfig.ProfileOrder?.Select(name => string.Equals(name, currentName, StringComparison.OrdinalIgnoreCase) ? newName : name).ToArray(),
            AccountOrder = appConfig.AccountOrder?.Select(id => string.Equals(id, AccountOrdering.Codex(currentName), StringComparison.OrdinalIgnoreCase) ? AccountOrdering.Codex(newName) : id).ToArray(),
            LastUpdatedAt = UtcNow(),
        });

        var cache = LoadUsageCache();
        if (cache.Accounts.Remove(currentName, out var usage))
        {
            cache.Accounts[newName] = usage;
            SaveUsageCache(cache);
        }
    }

    public void Delete(string profileName)
    {
        profileName = SanitizeProfileName(profileName);
        var profileDirectory = GetProfileDir(profileName);
        if (!Directory.Exists(profileDirectory))
        {
            return;
        }

        BackupIfChanged(GetProfileAuthPath(profileName), $"deleted-{profileName}");
        Directory.Delete(profileDirectory, recursive: true);
        var cache = LoadUsageCache();
        cache.Accounts.Remove(profileName);
        SaveUsageCache(cache);

        var config = LoadAppConfig();
        SaveAppConfig(config with
        {
            ActiveProfile = string.Equals(config.ActiveProfile, profileName, StringComparison.OrdinalIgnoreCase) ? null : config.ActiveProfile,
            ProfileOrder = config.ProfileOrder?.Where(name => !string.Equals(name, profileName, StringComparison.OrdinalIgnoreCase)).ToArray(),
            AccountOrder = config.AccountOrder?.Where(id => !string.Equals(id, AccountOrdering.Codex(profileName), StringComparison.OrdinalIgnoreCase)).ToArray(),
            LastUpdatedAt = UtcNow(),
        });
    }

    public ProfileMeta LoadMeta(string profileName)
    {
        profileName = SanitizeProfileName(profileName);
        var metaPath = Path.Combine(GetProfileDir(profileName), "meta.json");
        if (!File.Exists(metaPath))
        {
            return new ProfileMeta(profileName, null, null, _paths.CodexHome, null);
        }

        try
        {
            var node = JsonNode.Parse(File.ReadAllBytes(metaPath))?.AsObject();
            return new ProfileMeta(
                Name: profileName, // Directory names are authoritative; metadata never selects another path.
                CreatedAt: ReadString(node, "CreatedAt", "created_at"),
                UpdatedAt: ReadString(node, "UpdatedAt", "updated_at"),
                SourceCodexHome: ReadString(node, "SourceCodexHome", "source_codex_home") ?? _paths.CodexHome,
                Email: ReadString(node, "Email", "optional_display_email", "email"),
                IdentityFingerprint: ReadString(node, "IdentityFingerprint", "identity_fingerprint"),
                AuthFingerprint: ReadString(node, "AuthFingerprint", "auth_fingerprint"),
                LastRefresh: ReadString(node, "LastRefresh", "last_refresh"));
        }
        catch
        {
            return new ProfileMeta(profileName, null, null, _paths.CodexHome, null);
        }
    }

    // A parse/read failure must not silently enable Codex or overwrite the user's file
    // on the next reconciliation. Recovery is retried in a fresh service instance.
    private volatile bool _configUnavailable;
    internal string? ConfigurationWarning => _configUnavailable
        ? "No se puede leer app_config.json. Codex está en pausa. Revisa el archivo en la carpeta de datos y reinicia el gestor."
        : null;

    public AppConfig LoadAppConfig()
    {
        if (_configUnavailable) return DisabledConfig();
        if (!File.Exists(_paths.AppConfigPath) && !Directory.Exists(_paths.AppConfigPath))
        {
            return new AppConfig(null, null);
        }
        try
        {
            var node = JsonNode.Parse(File.ReadAllBytes(_paths.AppConfigPath)) as JsonObject
                ?? throw new InvalidDataException("La configuración debe ser un objeto JSON.");
            return new AppConfig(
                NormalizeProfileNameOrNull(ReadString(node, "ActiveProfile", "active_profile", "activeProfile")),
                ReadString(node, "LastUpdatedAt", "last_updated_at", "lastUpdatedAt"),
                ReadConfigSwitch(node, false, "StrictVerification", "strict_verification", "strictVerification"),
                ReadProfileOrder(node), ReadAccountOrder(node), ReadConfigSwitch(node, true, "CodexEnabled", "codex_enabled", "codexEnabled"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException)
        {
            _configUnavailable = true;
            _log("No se pudo leer la configuración. Se conserva el archivo.", ex);
            return DisabledConfig();
        }
    }

    private static AppConfig DisabledConfig() => new(null, null, StrictVerification: true, CodexEnabled: false);

    // Missing keys are valid in earlier configurations. An explicit but invalid switch
    // must not silently enable Codex or disable strict verification.
    private static bool ReadConfigSwitch(JsonObject node, bool fallback, params string[] aliases)
    {
        bool? result = null;
        foreach (var key in aliases)
        {
            if (!node.TryGetPropertyValue(key, out var item)) continue;
            if (item is not JsonValue value || !value.TryGetValue<bool>(out var parsed) || result is not null && result != parsed)
                throw new InvalidDataException("Preferencia no válida en app_config.json.");
            result = parsed;
        }
        return result ?? fallback;
    }

    private static string[]? ReadAccountOrder(JsonObject? node)
    {
        if (node?["AccountOrder"] is not JsonArray array) return null;
        return array.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var id) ? id : null)
            .OfType<string>().Where(id => id.Length is > 6 and <= 400 && !id.Any(char.IsControl)
                && (id.StartsWith("codex:", StringComparison.OrdinalIgnoreCase)
                    || id.StartsWith("provider:", StringComparison.OrdinalIgnoreCase)
                    || (id.StartsWith("claude:", StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(id.AsSpan(7), "N", out _))))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(10000).ToArray();
    }
    private string[]? ReadProfileOrder(JsonObject? node)
    {
        if (node?["ProfileOrder"] is not JsonArray array) return null;
        return array.OfType<JsonValue>().Select(value => value.TryGetValue<string>(out var name) ? NormalizeProfileNameOrNull(name) : null)
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(10000).ToArray();
    }

    public void SaveAppConfig(AppConfig config)
    {
        if (ConfigurationWarning is { } warning) throw new InvalidOperationException(warning);
        AtomicFile.WriteText(_paths.AppConfigPath, JsonSerializer.Serialize(config, JsonOptions));
    }

    public UsageCacheFile LoadUsageCache()
    {
        if (!File.Exists(_paths.UsageCachePath))
        {
            return EmptyUsageCache();
        }

        try
        {
            var node = JsonNode.Parse(File.ReadAllBytes(_paths.UsageCachePath))?.AsObject();
            var accountsNode = node?["Accounts"]?.AsObject() ?? node?["accounts"]?.AsObject();
            var accounts = new Dictionary<string, UsageRecord>(StringComparer.OrdinalIgnoreCase);
            if (accountsNode is null)
            {
                return new UsageCacheFile(accounts);
            }

            foreach (var item in accountsNode)
            {
                if (string.IsNullOrWhiteSpace(item.Key) || item.Value is not JsonObject usage)
                {
                    continue;
                }
                try
                {
                    accounts[item.Key] = UsageWindowClassifier.NormalizeCached(new UsageRecord
                    {
                        CheckedAt = ReadString(usage, "CheckedAt", "checked_at"),
                        Status = ReadString(usage, "Status", "status") ?? "never_checked",
                        Error = ReadString(usage, "Error", "error"),
                        HttpStatus = (usage["HttpStatus"] ?? usage["http_status"]) is JsonValue status && status.TryGetValue<int>(out var code) ? code : null,
                        RetryAfterSeconds = (usage["RetryAfterSeconds"] ?? usage["retry_after_seconds"]) is JsonValue retry && retry.TryGetValue<int>(out var seconds) ? seconds : null,
                        Email = ReadString(usage, "Email", "email")
                            ?? usage["account"]?["email"]?.GetValue<string?>(),
                        PlanType = ReadString(usage, "PlanType", "plan_type"),
                        Resets = usage["Resets"] is { } resets ? ResetInventory.ReadCache(System.Text.Json.JsonSerializer.SerializeToElement(resets)) : null,
                        SessionLimitNotApplicable = ReadBool(usage, "SessionLimitNotApplicable", "session_limit_not_applicable") ?? false,
                        Session = ReadUsageWindow(usage["Session"] ?? usage["session"] ?? usage["rateLimits"]?["primary"]),
                        Weekly = ReadUsageWindow(usage["Weekly"] ?? usage["weekly"] ?? usage["rateLimits"]?["secondary"]),
                    });
                }
                catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException or JsonException or ArgumentException)
                {
                    // A legacy or damaged entry must not erase the other accounts on the next save.
                    _log("Se omitió una lectura de cuota no válida.", null);
                }
            }
            return new UsageCacheFile(accounts);
        }
        catch
        {
            return EmptyUsageCache();
        }
    }

    public void SaveUsage(string profileName, UsageRecord usage)
    {
        var cache = LoadUsageCache();
        profileName = SanitizeProfileName(profileName);
        if (cache.Accounts.TryGetValue(profileName, out var previous))
            usage = usage.Status == "error"
                ? previous with { Status = "error", Error = usage.Error, HttpStatus = usage.HttpStatus, RetryAfterSeconds = usage.RetryAfterSeconds, Resets = previous.Resets?.Stale() }
                : usage with { Resets = ResetInventory.Merge(usage.Resets, previous.Resets) };
        cache.Accounts[profileName] = usage;
        SaveUsageCache(cache);
    }

    public void SaveUsageCache(UsageCacheFile cache) =>
        AtomicFile.WriteText(_paths.UsageCachePath, JsonSerializer.Serialize(cache, JsonOptions));

    public void WriteJournal(CredentialTransaction transaction) =>
        AtomicFile.WriteText(_paths.TransactionJournalPath, JsonSerializer.Serialize(transaction, JsonOptions));

    public CredentialTransaction? LoadJournal()
    {
        if (!File.Exists(_paths.TransactionJournalPath))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<CredentialTransaction>(File.ReadAllText(_paths.TransactionJournalPath));
        }
        catch (Exception ex)
        {
            _log("El diario transaccional no se pudo leer; se conserva para inspeccion.", ex);
            return null;
        }
    }

    public void ClearJournal()
    {
        if (File.Exists(_paths.TransactionJournalPath))
        {
            File.Delete(_paths.TransactionJournalPath);
        }
    }

    public async Task<bool> RecoverJournalAsync(CancellationToken cancellationToken = default)
    {
        var journal = LoadJournal();
        if (journal is null || !File.Exists(_paths.ActiveAuthPath))
        {
            return journal is null;
        }

        try
        {
            var active = await StableAuthFile.ReadAsync(_paths.ActiveAuthPath, cancellationToken: cancellationToken);
            if (string.Equals(active.Identity.Fingerprint, journal.TargetIdentityFingerprint, StringComparison.Ordinal)
                && (string.Equals(active.ContentFingerprint, journal.TargetAuthFingerprint, StringComparison.Ordinal)
                    || string.Equals(journal.Stage, "installed", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(journal.Stage, "verified", StringComparison.OrdinalIgnoreCase)))
            {
                var config = LoadAppConfig();
                SaveAppConfig(config with
                {
                    ActiveProfile = journal.TargetProfile,
                    LastUpdatedAt = UtcNow(),
                });
                ClearJournal();
                _log($"Transaccion '{journal.Id}' recuperada en el perfil de destino.", null);
                return true;
            }

            if (!string.IsNullOrWhiteSpace(journal.SourceProfile)
                && !string.IsNullOrWhiteSpace(journal.SourceAuthFingerprint)
                && string.Equals(active.ContentFingerprint, journal.SourceAuthFingerprint, StringComparison.Ordinal))
            {
                var config = LoadAppConfig();
                SaveAppConfig(config with
                {
                    ActiveProfile = journal.SourceProfile,
                    LastUpdatedAt = UtcNow(),
                });
                ClearJournal();
                _log($"Transaccion '{journal.Id}' recuperada en el perfil de origen.", null);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            _log("No se pudo reconciliar el diario transaccional; no se modificaron credenciales.", ex);
        }
        return false;
    }

    public string GetProfileAuthPath(string profileName) =>
        Path.Combine(GetProfileDir(profileName), "auth.json");

    public string SanitizeProfileName(string name)
    {
        var value = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("El nombre del perfil no puede estar vacio.");
        }
        if (!Regex.IsMatch(value, @"^[\p{L}\p{N}._ -]{1,64}$")
            || value is "." or ".." || value.EndsWith('.')
            || Regex.IsMatch(value, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\.|$)", RegexOptions.IgnoreCase))
        {
            throw new InvalidOperationException("El nombre del perfil contiene caracteres no permitidos.");
        }
        return value;
    }

    private void UpdateMetaFromSnapshot(string profileName, AuthSnapshot snapshot, bool preserveCreatedAt)
    {
        var current = LoadMeta(profileName);
        var createdAt = preserveCreatedAt ? current.CreatedAt ?? UtcNow() : UtcNow();
        SaveMeta(profileName, current with
        {
            Name = profileName,
            CreatedAt = createdAt,
            UpdatedAt = UtcNow(),
            SourceCodexHome = _paths.CodexHome,
            Email = snapshot.Identity.Email ?? current.Email,
            IdentityFingerprint = snapshot.Identity.Fingerprint,
            AuthFingerprint = snapshot.ContentFingerprint,
            LastRefresh = snapshot.LastRefresh?.ToString("O"),
        });
    }

    private void SaveMeta(string profileName, ProfileMeta meta)
    {
        var metaPath = Path.Combine(GetProfileDir(profileName), "meta.json");
        AtomicFile.WriteText(metaPath, JsonSerializer.Serialize(meta, JsonOptions));
    }

    private void BackupIfChanged(string filePath, string prefix)
    {
        if (!File.Exists(filePath))
        {
            return;
        }

        var content = File.ReadAllBytes(filePath);
        var fingerprint = AuthHash.Short(AuthHash.Bytes(content));
        var safePrefix = Regex.Replace(prefix, @"[^A-Za-z0-9._-]", "_");
        if (Directory.GetFiles(_paths.BackupsDir, $"{safePrefix}-*-{fingerprint}.bak").Length > 0)
        {
            return;
        }

        var backupPath = Path.Combine(
            _paths.BackupsDir,
            $"{safePrefix}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{fingerprint}.bak");
        AtomicFile.WriteBytes(backupPath, content);
    }

    private string GetProfileDir(string profileName)
    {
        var root = Path.GetFullPath(_paths.AccountsDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, SanitizeProfileName(profileName)));
        if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            || (Directory.Exists(candidate) && (File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0))
            throw new InvalidOperationException("La carpeta del perfil debe permanecer dentro de accounts y no puede ser un enlace.");
        return candidate;
    }

    private string? NormalizeProfileNameOrNull(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        try
        {
            return SanitizeProfileName(value);
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadString(JsonObject? node, params string[] properties)
    {
        foreach (var property in properties)
        {
            try
            {
                if (node?[property]?.GetValue<string?>()?.Trim() is { Length: > 0 } value)
                {
                    return value;
                }
            }
            catch
            {
            }
        }
        return null;
    }

    private static bool? ReadBool(JsonObject? node, params string[] properties)
    {
        foreach (var property in properties)
        {
            try
            {
                if (node?[property]?.GetValue<bool?>() is bool value)
                {
                    return value;
                }
            }
            catch
            {
            }
        }
        return null;
    }

    private static UsageWindow ReadUsageWindow(JsonNode? node) => new(
        node?["UsedPercent"]?.GetValue<double?>()
            ?? node?["usedPercent"]?.GetValue<double?>()
            ?? node?["used_percent"]?.GetValue<double?>(),
        node?["WindowDurationMins"]?.GetValue<int?>()
            ?? node?["windowDurationMins"]?.GetValue<int?>()
            ?? (node?["limit_window_seconds"]?.GetValue<int?>() is int seconds ? seconds / 60 : null),
        node?["ResetsAt"]?.GetValue<long?>()
            ?? node?["resetsAt"]?.GetValue<long?>()
            ?? node?["reset_at"]?.GetValue<long?>());

    private static UsageCacheFile EmptyUsageCache() =>
        new(new Dictionary<string, UsageRecord>(StringComparer.OrdinalIgnoreCase));

    private static string UtcNow() => DateTimeOffset.UtcNow.ToString("O");
}
