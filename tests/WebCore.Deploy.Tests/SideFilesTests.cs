/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.IO.Compression;
using System.Security.Cryptography;
using WebCore.Operations;

namespace WebCore.Deploy.Tests;

public sealed class SideFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "webcore-side-" + Guid.NewGuid().ToString("N"));
    private readonly string _publish;
    private readonly string _cache;

    public SideFilesTests()
    {
        _publish = Path.Combine(_root, "publish");
        _cache = Path.Combine(_root, "cache");
        Directory.CreateDirectory(_publish);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void SplitOutMovesTheFileIntoTheCacheUnderItsHashAndWritesTheManifest()
    {
        var bytes = "native library"u8.ToArray();
        File.WriteAllBytes(Path.Combine(_publish, "libonnxruntime.so"), bytes);

        var files = SideFiles.SplitOut(_publish, ["libonnxruntime.so"], _cache);

        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var file = Assert.Single(files);
        Assert.Equal(hash, file.Sha256);
        Assert.Equal(SideLoadedNativeFiles.HomePathFor("libonnxruntime.so", hash), file.HomePath);
        Assert.False(File.Exists(Path.Combine(_publish, "libonnxruntime.so")));
        Assert.Equal(bytes, File.ReadAllBytes(SideFiles.CachePath(_cache, file)));
        Assert.Equal(files, SideLoadedNativeFiles.Parse(File.ReadAllText(Path.Combine(_publish, SideLoadedNativeFiles.ManifestName))));
    }

    [Fact]
    public void SplitOutWithNoNamesWritesNoManifestAndLeavesFilesAlone()
    {
        File.WriteAllText(Path.Combine(_publish, "app.dll"), "x");

        var files = SideFiles.SplitOut(_publish, [], _cache);

        Assert.Empty(files);
        Assert.True(File.Exists(Path.Combine(_publish, "app.dll")));
        Assert.False(File.Exists(Path.Combine(_publish, SideLoadedNativeFiles.ManifestName)));
    }

    [Fact]
    public void SplitOutOfAMissingFileThrowsAndNamesIt()
    {
        var error = Assert.Throws<InvalidOperationException>(() => SideFiles.SplitOut(_publish, ["libmissing.so"], _cache));

        Assert.Contains("libmissing.so", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadFromZipReadsTheManifestOfABuild()
    {
        var published = Path.Combine(_root, "built");
        Directory.CreateDirectory(published);
        File.WriteAllText(Path.Combine(published, "app.dll"), "x");
        File.WriteAllText(Path.Combine(published, SideLoadedNativeFiles.ManifestName), SideLoadedNativeFiles.Serialize([new SideFile("libx.so", new string('a', 64), "site/native/aaaaaaaaaaaaaaaa/libx.so")]));
        var zip = Path.Combine(_root, "build.zip");
        ZipFile.CreateFromDirectory(published, zip);

        var files = SideFiles.ReadFromZip(zip);

        Assert.Equal("libx.so", Assert.Single(files).Name);
    }

    [Fact]
    public void ReadFromZipIsEmptyForABuildWithoutAManifest()
    {
        var published = Path.Combine(_root, "plain");
        Directory.CreateDirectory(published);
        File.WriteAllText(Path.Combine(published, "app.dll"), "x");
        var zip = Path.Combine(_root, "plain.zip");
        ZipFile.CreateFromDirectory(published, zip);

        Assert.Empty(SideFiles.ReadFromZip(zip));
    }
}
