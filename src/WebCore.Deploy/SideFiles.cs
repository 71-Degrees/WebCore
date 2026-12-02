/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.IO.Compression;
using System.Security.Cryptography;
using WebCore.Operations;

namespace WebCore.Deploy;

/// <summary>Moves the side files (see <see cref="SideLoadedNativeFiles"/>) out of a publish folder into the local cache, and reads their manifest back out of a build zip.</summary>
internal static class SideFiles
{
    /// <summary>Takes each named file out of the publish folder into the cache (under its hash) and writes the manifest in its place. Writes nothing when no names are given.</summary>
    internal static IReadOnlyList<SideFile> SplitOut(string publishDir, IReadOnlyList<string> names, string cacheDir)
    {
        if (names.Count == 0)
        {
            return [];
        }

        var files = names.Select(name => SplitOne(publishDir, name, cacheDir)).ToList();
        File.WriteAllText(Path.Combine(publishDir, SideLoadedNativeFiles.ManifestName), SideLoadedNativeFiles.Serialize(files));
        return files;
    }

    /// <summary>The side files listed in a build zip's manifest; empty when the zip has none.</summary>
    internal static IReadOnlyList<SideFile> ReadFromZip(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        var entry = archive.GetEntry(SideLoadedNativeFiles.ManifestName);
        if (entry is null)
        {
            return [];
        }

        using var reader = new StreamReader(entry.Open());
        return SideLoadedNativeFiles.Parse(reader.ReadToEnd());
    }

    /// <summary>Where a side file is kept locally, by its hash: the same folder name the server uses.</summary>
    internal static string CachePath(string cacheDir, SideFile file) => Path.Combine(cacheDir, file.Sha256[..16], file.Name);

    private static SideFile SplitOne(string publishDir, string name, string cacheDir)
    {
        var path = Path.Combine(publishDir, name);
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"deploy.json lists the side file '{name}', but the published build has no such file.");
        }

        var sha256 = Sha256Of(path);
        var file = new SideFile(name, sha256, SideLoadedNativeFiles.HomePathFor(name, sha256));
        var cached = CachePath(cacheDir, file);
        if (!File.Exists(cached))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
            File.Copy(path, cached);
        }

        File.Delete(path);
        return file;
    }

    private static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
