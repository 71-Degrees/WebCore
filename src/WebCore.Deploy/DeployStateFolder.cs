/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy;

/// <summary>
/// Where an app's deploy state lives (state.json, the build zips, perf history, the side-file cache), and the one-time copy out of the old
/// <c>%LOCALAPPDATA%\&lt;App&gt;Deploy</c> folder.
/// </summary>
/// <remarks>
/// The old folder split in two (2026-12-02): a process started by a packaged (MSIX) app such as the Claude desktop app has its AppData writes
/// redirected into <c>%LOCALAPPDATA%\Packages\&lt;package&gt;\LocalCache\Local</c>, and inside the package that copy shadows the real one. So a
/// deploy run from one shell recorded a build another shell never saw, and rollback, promotion and the quick push read the wrong history.
/// AppData is the only place that is redirected, so state now lives outside it, where every process sees the same files.
/// </remarks>
internal static class DeployStateFolder
{
    internal const string RootVariable = "WEBCORE_DEPLOY_STATE";
    internal const string WindowsRoot = @"C:\71Degrees\deploy-state";
    internal const string MarkerName = "migrated-from.txt";

    // Scratch files of a run in progress: never worth carrying over.
    private static readonly HashSet<string> Scratch = new(StringComparer.OrdinalIgnoreCase) { "deploying.zip", "delta.zip", "publish-tmp" };

    /// <summary>The app's state folder, created, with the old folders' contents copied in the first time.</summary>
    internal static string Prepare(string app)
    {
        var dir = Path.Combine(Root(Environment.GetEnvironmentVariable(RootVariable)), app);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var line in Migrate(dir, LegacyFolders(localAppData, app)))
        {
            Console.WriteLine(line);
        }

        return dir;
    }

    internal static string Root(string? configured) =>
        !string.IsNullOrWhiteSpace(configured) ? configured
        : OperatingSystem.IsWindows() ? WindowsRoot
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "71Degrees", "deploy-state");

    /// <summary>The old state folders that exist: the real AppData one and each packaged app's redirected copy.</summary>
    internal static IReadOnlyList<string> LegacyFolders(string localAppData, string app)
    {
        var name = app + "Deploy";
        var found = new List<string>();
        if (Directory.Exists(Path.Combine(localAppData, name)))
        {
            found.Add(Path.Combine(localAppData, name));
        }

        var packages = Path.Combine(localAppData, "Packages");
        if (Directory.Exists(packages))
        {
            found.AddRange(Directory.GetDirectories(packages)
                .Select(p => Path.Combine(p, "LocalCache", "Local", name))
                .Where(Directory.Exists));
        }

        return found;
    }

    /// <summary>
    /// Copies the old folders into <paramref name="target"/> once, the newer file winning where two hold the same name, and leaves a marker so it
    /// never runs again. The old folders are left as they were. Returns what it did, one line each, for the console.
    /// </summary>
    internal static IReadOnlyList<string> Migrate(string target, IReadOnlyList<string> legacy)
    {
        var marker = Path.Combine(target, MarkerName);
        if (File.Exists(marker))
        {
            return [];
        }

        Directory.CreateDirectory(target);
        var lines = new List<string>();
        foreach (var source in legacy)
        {
            var copied = CopyNewer(source, target);
            lines.Add($"Deploy state: copied {copied} file(s) from {source} into {target}.");
        }

        File.WriteAllLines(marker, legacy.Count == 0 ? ["(nothing to copy)"] : legacy);
        return lines;
    }

    /// <summary>The state with every recorded zip looked up in <paramref name="dir"/> by file name, so a moved folder keeps its rollback targets.</summary>
    internal static DeployState Rebased(DeployState state, string dir) => new()
    {
        Current = Rebase(state.Current, dir),
        Previous = Rebase(state.Previous, dir),
    };

    private static Dictionary<string, DeployedBuild> Rebase(Dictionary<string, DeployedBuild> builds, string dir) =>
        builds.ToDictionary(b => b.Key, b => b.Value with { Zip = Path.Combine(dir, Path.GetFileName(b.Value.Zip)) });

    private static int CopyNewer(string source, string target)
    {
        var copied = 0;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            if (Scratch.Contains(relative.Split(Path.DirectorySeparatorChar)[0]))
            {
                continue;
            }

            var destination = Path.Combine(target, relative);
            if (File.Exists(destination) && File.GetLastWriteTimeUtc(destination) >= File.GetLastWriteTimeUtc(file))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
            copied++;
        }

        return copied;
    }
}
