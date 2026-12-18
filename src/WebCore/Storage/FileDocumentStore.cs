/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebCore.Storage;

/// <summary>
/// A folder of JSON files as an <see cref="IDocumentStore"/>. Writes go through a temp file and a move, so a save can never leave a half-written file behind, even when two saves race.
/// A file's version is the hash of its bytes, so a conditional write compares what is on disk, not what was read.
/// </summary>
public sealed class FileDocumentStore : IDocumentStore, IVersionedDocumentStore, IDisposable
{
    private static readonly JsonSerializerOptions DefaultSerializerOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _folder;
    private readonly JsonSerializerOptions _json;
    private const int ReadRetries = 3;
    private const int WriteRetries = 8;

    private readonly object _moveLock = new();

    // Serializes the conditional writes, so the compare of a version and the move that follows it cannot interleave with another conditional write.
    private readonly SemaphoreSlim _versionGate = new(1, 1);

    public FileDocumentStore(string folder, JsonSerializerOptions? json = null)
    {
        _folder = folder;
        _json = json ?? DefaultSerializerOptions;
        Directory.CreateDirectory(_folder);
    }

    public async Task<T?> GetAsync<T>(string name, CancellationToken cancellationToken = default)
    {
        var path = PathFor(name);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var stream = File.OpenRead(path);
                return await JsonSerializer.DeserializeAsync<T>(stream, _json, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return default;
            }
            catch (JsonException)
            {
                // The same answer a blob gives for a corrupt document: absent. Callers cannot tell it from "never saved", so the list and the editor simply do not show it.
                return default;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < ReadRetries)
            {
                // A save renames a file into place at this moment; Windows can briefly refuse readers.
                await Task.Delay(10 * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public Task<bool> ExistsAsync(string name, CancellationToken cancellationToken = default) =>
        Task.FromResult(File.Exists(PathFor(name)));

    /// <summary>Releases the lock that orders conditional writes; the store is not used after this.</summary>
    public void Dispose() => _versionGate.Dispose();

    public async Task<VersionedDocument<T>?> GetVersionedAsync<T>(string name, CancellationToken cancellationToken = default)
    {
        var bytes = await ReadBytesAsync(name, cancellationToken).ConfigureAwait(false);
        if (bytes is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(bytes, _json) is { } value ? new VersionedDocument<T>(value, VersionOf(bytes)) : null;
        }
        catch (JsonException)
        {
            // Absent, as GetAsync treats a corrupt file: the caller cannot tell it from "never saved".
            return null;
        }
    }

    public async Task SetAsync<T>(string name, T value, CancellationToken cancellationToken = default)
    {
        var (path, tempPath, _) = await WriteTempAsync(name, value, cancellationToken).ConfigureAwait(false);
        await MoveIntoPlaceAsync(tempPath, path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> TrySetIfVersionAsync<T>(string name, T value, string? version, CancellationToken cancellationToken = default)
    {
        await _versionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await TrySetIfVersionLockedAsync(name, value, version, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _versionGate.Release();
        }
    }

    private async Task<string?> TrySetIfVersionLockedAsync<T>(string name, T value, string? version, CancellationToken cancellationToken)
    {
        if (version is not null && !await CurrentVersionIsAsync(name, version, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var (path, tempPath, newVersion) = await WriteTempAsync(name, value, cancellationToken).ConfigureAwait(false);
        await MoveIntoPlaceAsync(tempPath, path, cancellationToken).ConfigureAwait(false);
        return newVersion;
    }

    /// <summary>True when the file exists and its bytes hash to <paramref name="version"/>; a missing file is not that version.</summary>
    private async Task<bool> CurrentVersionIsAsync(string name, string version, CancellationToken cancellationToken) =>
        await ReadBytesAsync(name, cancellationToken).ConfigureAwait(false) is { } current && VersionOf(current) == version;

    public async Task<bool> TrySetIfNotExistsAsync<T>(string name, T value, CancellationToken cancellationToken = default)
    {
        var (path, tempPath, _) = await WriteTempAsync(name, value, cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_moveLock)
            {
                File.Move(tempPath, path, overwrite: false);   // refuses when the destination exists, which is what makes two racing creators unable to both succeed
            }

            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            File.Delete(tempPath);
            return false;
        }
    }

    /// <summary>Writes the value to a uniquely named temp file next to its destination, so the final move is the only moment the document changes. Returns the version of the bytes written.</summary>
    private async Task<(string Path, string TempPath, string Version)> WriteTempAsync<T>(string name, T value, CancellationToken cancellationToken)
    {
        var path = PathFor(name);
        Directory.CreateDirectory(_folder);   // the folder may have been removed since construction (a cleared cache, a restored backup)
        var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, _json);
        await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken).ConfigureAwait(false);
        return (path, tempPath, VersionOf(bytes));
    }

    private async Task MoveIntoPlaceAsync(string tempPath, string path, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                lock (_moveLock)
                {
                    File.Move(tempPath, path, overwrite: true);   // on Windows two moves onto one destination at once can throw; the move itself takes microseconds, so one lock is plenty
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < WriteRetries)
            {
                // A reader has the document open (or a file replaced a moment ago is still being closed): Windows refuses the rename with "Access to the path is denied" for a few milliseconds, the same moment readers retry for (GetAsync).
                await Task.Delay(10 * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The file's bytes, or null when there is no file; the same retry GetAsync makes while a save renames a file into place.</summary>
    private async Task<byte[]?> ReadBytesAsync(string name, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await File.ReadAllBytesAsync(PathFor(name), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < ReadRetries)
            {
                // A save renames a file into place at this moment; Windows can briefly refuse readers.
                await Task.Delay(10 * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The version of a file: the lowercase hex SHA-256 of its bytes.</summary>
    private static string VersionOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));


    public Task<bool> DeleteAsync(string name, CancellationToken cancellationToken = default) => FileOps.DeleteAsync(PathFor(name));

    public async IAsyncEnumerable<(string Name, T Value)> ListAsync<T>([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var file in JsonFiles())
        {
            if (await GetAsync<T>(file.Name, cancellationToken).ConfigureAwait(false) is { } value)
            {
                yield return (file.Name, value);
            }
        }
    }

    public async IAsyncEnumerable<(string Name, string Version)> ListNamesWithVersionAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var file in JsonFiles())
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return (file.Name, $"{file.LastWriteTimeUtc.Ticks}-{file.Length}");
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    private IEnumerable<FileInfo> JsonFiles() =>
        Directory.Exists(_folder) ? new DirectoryInfo(_folder).EnumerateFiles("*.json") : [];

    private string PathFor(string name) => Path.Combine(_folder, Path.GetFileName(name));
}
