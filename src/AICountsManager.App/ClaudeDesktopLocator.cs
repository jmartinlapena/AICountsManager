namespace AICountsManager;

// Claude Desktop keeps its profile in a different folder depending on how it was installed,
// and recent builds move it out of the package while the app keeps running.
internal static class ClaudeDesktopLocator
{
    // Direct download and Microsoft Store packages.
    private static readonly string[] Families = ["Claude_pzs8sxrjxfjjc", "AnthropicPBC.Claude_fnn82j28hfe8t"];

    internal static string Find() => Find(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static string Find(string appData, string localAppData)
    {
        var candidates = Candidates(appData, localAppData);
        return candidates.Where(HoldsProfile).OrderByDescending(c => File.GetLastWriteTimeUtc(Path.Combine(c, "config.json"))).FirstOrDefault()
            ?? candidates[^1];
    }

    // True when a path recorded earlier is one of this user's Claude folders whose profile has moved away.
    internal static bool Moved(string previous) => Moved(previous, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static bool Moved(string previous, string appData, string localAppData) =>
        Candidates(appData, localAppData).Any(c => Path.GetFullPath(c).Equals(Path.GetFullPath(previous), StringComparison.OrdinalIgnoreCase))
        && !HoldsProfile(previous);

    private static string[] Candidates(string appData, string localAppData) =>
    [
        .. Families.Select(f => Path.Combine(localAppData, "Claude-Data", f.ToLowerInvariant())),
        .. Families.Select(f => Path.Combine(localAppData, "Packages", f, "LocalCache", "Roaming", "Claude")),
        Path.Combine(appData, "Claude"),
    ];

    private static bool HoldsProfile(string directory)
    {
        try
        {
            return File.Exists(Path.Combine(directory, "config.json")) && File.Exists(Path.Combine(directory, "Local State"))
                // Claude leaves this marker behind in a folder it has moved away from.
                && !Directory.EnumerateFiles(directory, ".user-data-left.*").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
