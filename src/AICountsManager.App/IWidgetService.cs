namespace AICountsManager;

// The panel receives data and sends explicit commands. It never needs a profile path
// or a provider implementation to query an account on its own.
internal interface IWidgetService
{
    DashboardState BuildDashboardState();
    IReadOnlyList<CurrentProviderSetting> CurrentProviders { get; }
    Task SetCurrentProviderEnabledAsync(string id, bool enabled);
    Task SetAccountOrderAsync(IReadOnlyList<string> ids, CancellationToken token = default);
    TokenHistorySnapshot History { get; }
    Task<TokenHistorySnapshot> RefreshHistoryAsync(CancellationToken token);
    Task<string> RefreshAllUsageAsync(IProgress<string>? progress, CancellationToken token);
    bool CanManageClaude { get; }
    string? PendingClaudeName { get; }
    string? PendingCodexName { get; }
    Task<string?> BeginProviderAccountAsync(string provider, string name, CancellationToken token = default);
    Task CancelProviderAccountAsync(string provider, CancellationToken token = default);
    Task RenameProviderAccountAsync(string provider, string id, string name, CancellationToken token = default);
    Task DeleteProviderAccountAsync(string provider, string id, CancellationToken token = default);
    Task<AccountActivationResult> ActivateProviderAccountAsync(string provider, string id, bool reauthenticate = false, CancellationToken token = default);
    Task SetStrictVerificationAsync(bool enabled, CancellationToken token = default);
    bool StartupShortcutExists();
    void SetStartupEnabled(bool enabled);
    void EnsureFileModeConfig();
    void OpenFolder(string path);
    void WriteDiagnostic(string operation, Exception error);
}
