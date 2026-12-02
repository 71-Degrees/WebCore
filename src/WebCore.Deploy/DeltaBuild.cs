/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.IO.Compression;

namespace WebCore.Deploy;

/// <summary>What a changed-files push would send: the files, or the reason the whole build has to go instead.</summary>
internal sealed record DeltaPlan(IReadOnlyList<string> Changed, string? WhyNot);

/// <summary>Compares two build zips by file. A changed-files push can only add or overwrite files, so it is safe only when the new build removes none.</summary>
internal static class DeltaBuild
{
    /// <summary>Changed: the files of the new build that the previous one lacks or holds with other bytes (CRC and length), in the new build's order. Any file the previous build had and the new one lacks sets WhyNot.</summary>
    internal static DeltaPlan Plan(string previousZip, string newZip)
    {
        using var previous = ZipFile.OpenRead(previousZip);
        using var current = ZipFile.OpenRead(newZip);
        var before = FileEntries(previous).ToDictionary(e => e.FullName, e => (e.Crc32, e.Length), StringComparer.Ordinal);
        var after = FileEntries(current).ToList();
        var afterNames = after.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal);

        var removed = before.Keys.Where(name => !afterNames.Contains(name)).ToList();
        if (removed.Count > 0)
        {
            return new DeltaPlan([], $"the new build removes {removed.Count} file(s) (e.g. {removed[0]}), and a changed-files push never deletes");
        }

        var changed = after
            .Where(e => !before.TryGetValue(e.FullName, out var old) || old != (e.Crc32, e.Length))
            .Select(e => e.FullName)
            .ToList();
        return changed.Count == 0
            ? new DeltaPlan([], "nothing changed since the running build")
            : new DeltaPlan(changed, null);
    }

    /// <summary>Writes deltaZip (replacing any earlier one) holding exactly the named entries of newZip, with the same names and bytes.</summary>
    internal static void Write(string newZip, IReadOnlyList<string> entries, string deltaZip)
    {
        File.Delete(deltaZip);
        using var source = ZipFile.OpenRead(newZip);
        using var target = ZipFile.Open(deltaZip, ZipArchiveMode.Create);
        foreach (var name in entries)
        {
            var from = source.GetEntry(name) ?? throw new InvalidOperationException($"The build has no file {name}.");
            using var input = from.Open();
            using var output = target.CreateEntry(name).Open();
            input.CopyTo(output);
        }
    }

    // Folders have names ending in '/' and carry no bytes, so they are not compared.
    private static IEnumerable<ZipArchiveEntry> FileEntries(ZipArchive archive) => archive.Entries.Where(e => !e.FullName.EndsWith('/'));
}
