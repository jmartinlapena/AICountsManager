using System.Runtime.InteropServices;
using AICountsManager;

namespace AICountsManager.Tests;

internal static partial class Program
{
    private static string Touch(params string[] parts)
    {
        var path = Path.Combine(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{}");
        return path;
    }

    private static Task CodexLocationsAsync() => InTemporaryStoreAsync(paths =>
    {
        var root = Path.Combine(paths.AppHome, "codex-locations");
        string local = Path.Combine(root, "local"), roaming = Path.Combine(root, "roaming"), shim = Path.Combine(roaming, "npm");
        var search = new CodexSearchRoots(null, shim, local, roaming, [], Architecture.X64);
        Touch(shim, "codex"); Touch(shim, "codex.cmd");
        Check(CodexBinaryLocator.Find(search) is null, "A script shim was offered as the Codex executable.");
        var npm = Touch(shim, "node_modules", "@openai", "codex", "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe");
        Check(CodexBinaryLocator.Find(search) == npm, "The executable inside the npm installation was not found.");
        var arm = Touch(shim, "node_modules", "@openai", "codex-win32-arm64", "vendor", "aarch64-pc-windows-msvc", "bin", "codex.exe");
        Check(CodexBinaryLocator.Find(search with { Architecture = Architecture.Arm64 }) == arm, "The ARM64 npm executable was not selected.");
        var copy = Touch(local, "OpenAI", "Codex", "bin", "abc123", "codex.exe");
        Check(CodexBinaryLocator.Find(search) == copy, "The desktop app copy was not found.");
        var older = Path.Combine(root, "OpenAI.Codex_26.99.0.0_x64__test"); var newer = Path.Combine(root, "OpenAI.Codex_26.100.0.0_x64__test");
        Touch(older, "app", "resources", "codex.exe");
        var packaged = Touch(newer, "app", "resources", "codex.exe");
        search = search with { PackageFolders = [older, newer] };
        Check(CodexBinaryLocator.Find(search) == packaged, "The newest Store package was not selected by version.");
        var direct = Touch(root, "tools", "codex.exe");
        search = search with { Path = shim + ";\"" + Path.GetDirectoryName(direct) + "\"" };
        Check(CodexBinaryLocator.Find(search) == direct, "codex.exe on PATH lost its priority.");
        Check(CodexBinaryLocator.Find(search with { Override = npm }) == npm, "CODEX_BINARY was ignored.");
        return Task.CompletedTask;
    });

    private static Task ClaudeLocationsAsync() => InTemporaryStoreAsync(paths =>
    {
        var root = Path.Combine(paths.AppHome, "claude-locations");
        string local = Path.Combine(root, "local"), roaming = Path.Combine(root, "roaming");
        var classic = Path.Combine(roaming, "Claude");
        var package = Path.Combine(local, "Packages", "AnthropicPBC.Claude_fnn82j28hfe8t", "LocalCache", "Roaming", "Claude");
        var store = Path.Combine(local, "Claude-Data", "anthropicpbc.claude_fnn82j28hfe8t");
        var direct = Path.Combine(local, "Claude-Data", "claude_pzs8sxrjxfjjc");
        Check(ClaudeDesktopLocator.Find(roaming, local) == classic, "Without Claude the classic folder is no longer the default.");
        void Profile(string folder, int day) { Touch(folder, "Local State"); File.SetLastWriteTimeUtc(Touch(folder, "config.json"), new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc)); }
        Profile(classic, 1);
        Check(ClaudeDesktopLocator.Find(roaming, local) == classic, "The classic profile was not found.");
        Profile(package, 2);
        Check(ClaudeDesktopLocator.Find(roaming, local) == package, "The private package profile was not found.");
        Touch(package, ".user-data-left.anthropicpbc.claude_fnn82j28hfe8t");
        Check(ClaudeDesktopLocator.Find(roaming, local) == classic, "A folder marked as left behind was still used.");
        Profile(store, 3);
        Check(ClaudeDesktopLocator.Find(roaming, local) == store, "The moved Store profile was not found.");
        Profile(direct, 4);
        Check(ClaudeDesktopLocator.Find(roaming, local) == direct, "The most recently used profile was not selected.");
        Check(ClaudeDesktopLocator.Moved(package, roaming, local), "A left-behind folder was not recognised as moved.");
        Check(!ClaudeDesktopLocator.Moved(store, roaming, local), "A folder that still holds a profile was treated as moved.");
        Check(!ClaudeDesktopLocator.Moved(Path.Combine(root, "elsewhere"), roaming, local), "An unrelated folder was treated as this installation.");
        return Task.CompletedTask;
    });

    private static Task ClaudeMovedProfileAsync() => InTemporaryStoreAsync(async paths =>
    {
        using var fixture = new ClaudeFixtureStore(paths); fixture.Login(DesktopAccount);
        var moved = Path.Combine(paths.AppHome, "moved-desktop");
        var current = fixture.Desktop;
        var journal = Path.Combine(paths.TransactionsDir, "claude-moved-rollback.bin");
        var archive = new ClaudeSessionArchive(fixture.Desktop, fixture.Code, fixture.CodeConfig, journal, fixture.Http, () => fixture.Running,
            () => current, previous => previous.Equals(Path.GetFullPath(fixture.Desktop), StringComparison.OrdinalIgnoreCase) && !Directory.Exists(previous));
        var original = File.ReadAllBytes(Path.Combine(fixture.Desktop, "config.json"));
        Check(!archive.Relocate(), "An unchanged location was reported as moved.");
        // Claude opens in the middle of a change, so the recovery copy stays pending.
        archive.AfterWriteForTesting = step => { if (step == 1) { fixture.Running = true; throw new IOException("interrupted"); } };
        try { archive.Apply(ClaudeSessionArchive.Empty); } catch (IOException) { }
        Check(archive.HasRecovery, "The interrupted change left no recovery copy.");
        fixture.Running = false;
        Directory.Move(fixture.Desktop, moved); current = moved;
        Check(archive.Relocate() && archive.DesktopHome == moved, "The archive did not follow the moved profile.");
        archive.Recover();
        Check(!archive.HasRecovery && File.ReadAllBytes(Path.Combine(moved, "config.json")).AsSpan().SequenceEqual(original), "Recovery did not restore the moved profile.");
        Check((await archive.IdentifyAsync(archive.Capture(), default))?.Account == DesktopAccount, "The moved session can no longer be read.");
    });
}
