/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy.Tests;

public sealed class DeployStateFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "webcore-state-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void LegacyFoldersFindsTheRealFolderAndEachPackagedAppsRedirectedCopy()
    {
        var real = Folder("Local", "SampleDeploy");
        var redirected = Folder("Local", "Packages", "Claude_abc", "LocalCache", "Local", "SampleDeploy");
        Folder("Local", "Packages", "Other_xyz", "LocalCache", "Local");

        var found = DeployStateFolder.LegacyFolders(Path.Combine(_root, "Local"), "Sample");

        Assert.Equal([real, redirected], found);
    }

    [Fact]
    public void MigrateTakesTheNewerFileOfEachNameAndEveryZipFromBothFolders()
    {
        var older = Folder("old-a");
        var newer = Folder("old-b");
        Write(older, "state.json", "old state", DaysAgo(10));
        Write(older, "build-aaaa.zip", "a", DaysAgo(10));
        Write(newer, "state.json", "new state", DaysAgo(1));
        Write(newer, "build-bbbb.zip", "b", DaysAgo(1));
        Write(newer, Path.Combine("side", "abc123", "libonnxruntime.so"), "native", DaysAgo(1));
        Write(newer, "deploying.zip", "scratch", DaysAgo(1));
        var target = Path.Combine(_root, "state", "Sample");

        // The newer folder first, so the older one must not overwrite it.
        var lines = DeployStateFolder.Migrate(target, [newer, older]);

        Assert.Equal(2, lines.Count);
        Assert.Equal("new state", File.ReadAllText(Path.Combine(target, "state.json")));
        Assert.True(File.Exists(Path.Combine(target, "build-aaaa.zip")));
        Assert.True(File.Exists(Path.Combine(target, "build-bbbb.zip")));
        Assert.Equal("native", File.ReadAllText(Path.Combine(target, "side", "abc123", "libonnxruntime.so")));
        Assert.False(File.Exists(Path.Combine(target, "deploying.zip")));
        Assert.True(File.Exists(Path.Combine(older, "state.json")), "the old folders are left as they were");
    }

    [Fact]
    public void MigrateRunsOnceEvenWhenTheOldFolderChangesLater()
    {
        var old = Folder("old");
        Write(old, "state.json", "first", DaysAgo(2));
        var target = Path.Combine(_root, "state", "Sample");
        DeployStateFolder.Migrate(target, [old]);

        Write(old, "state.json", "written later by a stray run", DateTime.UtcNow);
        var lines = DeployStateFolder.Migrate(target, [old]);

        Assert.Empty(lines);
        Assert.Equal("first", File.ReadAllText(Path.Combine(target, "state.json")));
    }

    [Fact]
    public void MigrateWithNothingToCopyStillLeavesTheMarker()
    {
        var target = Path.Combine(_root, "state", "Sample");

        DeployStateFolder.Migrate(target, []);

        Assert.True(File.Exists(Path.Combine(target, DeployStateFolder.MarkerName)));
    }

    [Fact]
    public void RebasedLooksEveryRecordedZipUpInTheNewFolder()
    {
        var state = new DeployState
        {
            Current = { ["prod"] = new DeployedBuild("1.0.0+bbbb", @"C:\Users\me\AppData\Local\SampleDeploy\build-bbbb.zip", DateTimeOffset.UnixEpoch) },
            Previous = { ["prod"] = new DeployedBuild("1.0.0+aaaa", @"C:\Users\me\AppData\Local\SampleDeploy\build-aaaa.zip", DateTimeOffset.UnixEpoch) },
        };

        var rebased = DeployStateFolder.Rebased(state, _root);

        Assert.Equal(Path.Combine(_root, "build-bbbb.zip"), rebased.Current["prod"].Zip);
        Assert.Equal(Path.Combine(_root, "build-aaaa.zip"), rebased.Previous["prod"].Zip);
        Assert.Equal("1.0.0+bbbb", rebased.Current["prod"].Version);
    }

    [Fact]
    public void RootIsTheConfiguredFolderWhenOneIsSetAndOutsideAppDataOtherwise()
    {
        Assert.Equal(_root, DeployStateFolder.Root(_root));
        var fallback = DeployStateFolder.Root(null);
        Assert.DoesNotContain(@"\AppData\", fallback, StringComparison.OrdinalIgnoreCase);
    }

    private string Folder(params string[] parts)
    {
        var dir = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Write(string dir, string relative, string text, DateTime writtenUtc)
    {
        var path = Path.Combine(dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, writtenUtc);
    }

    private static DateTime DaysAgo(int days) => DateTime.UtcNow.AddDays(-days);
}
