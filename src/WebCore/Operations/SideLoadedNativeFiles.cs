/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WebCore.Operations;

/// <summary>One native library kept out of the build zip: its file name, the SHA-256 of its bytes, and where it lives under the App Service home folder.</summary>
public sealed record SideFile(string Name, string Sha256, string HomePath);

/// <summary>
/// Native libraries that never change (a 33 MB onnxruntime) are uploaded to the App Service once, under a folder named by their content hash, instead of in every build.
/// The deploy tool writes the manifest (<see cref="ManifestName"/>) into the build; the app reads it and resolves those libraries from there. Shared by both sides: the deploy tool
/// writes the manifest and the app reads it, so the two cannot drift.
/// </summary>
public static class SideLoadedNativeFiles
{
    /// <summary>The manifest's file name in the build, beside the app's dll.</summary>
    public const string ManifestName = "side-files.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>The home-relative path a library with this hash is uploaded to. The hash folder is never deleted, so an old build keeps finding its own copy after a deploy of a new one.</summary>
    public static string HomePathFor(string name, string sha256) => $"site/native/{sha256[..16]}/{name}";

    public static string Serialize(IReadOnlyList<SideFile> files) =>
        JsonSerializer.Serialize(new Manifest { Files = files.ToList() }, Json);

    /// <summary>The files a manifest lists; empty for empty or malformed JSON. A build without a readable manifest simply loads nothing from the side folder.</summary>
    public static IReadOnlyList<SideFile> Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Manifest>(json, Json)?.Files ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The uploaded copy of a library the runtime asked for by <paramref name="libraryName"/>, or null when there is none (or no home folder to look in).</summary>
    public static string? PathFor(IReadOnlyList<SideFile> files, string libraryName, string? home)
    {
        if (string.IsNullOrEmpty(home))
        {
            return null;
        }

        var candidates = new[] { libraryName, "lib" + libraryName + ".so", libraryName + ".so", libraryName + ".dll", "lib" + libraryName };
        var match = files.FirstOrDefault(f => candidates.Any(c => string.Equals(c, f.Name, StringComparison.Ordinal)));
        return match is null ? null : Path.Combine(home, match.HomePath.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// Call once, at startup, before the library is first used. Hooks <see cref="AssemblyLoadContext.ResolvingUnmanagedDll"/>, which fires only after normal probing has failed, so
    /// local development (where the file sits beside the dll) is unaffected. The home folder is /home on Linux and D:\home on Windows; the deploy tool puts the file there once.
    /// No static state is kept: the handler captures the manifest it was given.
    /// </summary>
    public static void Enable()
    {
        var manifest = Path.Combine(AppContext.BaseDirectory, ManifestName);
        if (!File.Exists(manifest))
        {
            return;
        }

        var files = Parse(File.ReadAllText(manifest));
        if (files.Count == 0)
        {
            return;
        }

        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, libraryName) => Load(files, libraryName);
    }

    private static IntPtr Load(IReadOnlyList<SideFile> files, string libraryName)
    {
        // App Service sets HOME to its home folder; /home is the Linux home folder in case a container's HOME points at the user's own (/root) instead.
        var path = new[] { Environment.GetEnvironmentVariable("HOME"), "/home" }
            .Select(home => PathFor(files, libraryName, home))
            .FirstOrDefault(candidate => candidate is not null && File.Exists(candidate));
        return path is null ? IntPtr.Zero : NativeLibrary.Load(path);
    }

    // A plain class rather than a record, so the JSON reader can fill it through its setter.
    private sealed class Manifest
    {
        public List<SideFile>? Files { get; set; }
    }
}
