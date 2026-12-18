/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace WebCore.Storage.Blob;

/// <summary>
/// Generic blob primitives shared by every Blob*Repository - the blob-storage counterpart to the
/// local Json*/File* repositories' common temp-file-then-move/enumerate/read-with-JsonException-
/// catch pattern. Unlike a local file write, a blob PUT is already atomic on its own (no reader
/// can ever observe a half-written blob), so there's no temp-blob-then-rename dance needed here -
/// that local-disk workaround simply doesn't apply to blob storage.
///
/// Covers both JSON-serialized records (every repository except sponsor logos) and raw bytes
/// (<see cref="GetBytesAsync"/>/<see cref="SetBytesAsync"/>, used by
/// <c>SponsorLogoRepository</c>) against the same container, rather than duplicating the
/// container-management/exists/delete plumbing in a second near-identical class.
/// </summary>
public class BlobJsonStore : IDocumentStore, IBinaryStore, IVersionedDocumentStore
{
    /// <summary>The JSON rules a store uses when the caller passes none.</summary>
    private static readonly JsonSerializerOptions DefaultSerializerOptions = new()
    {
        WriteIndented = true,
    };

    /// <summary>How many blob reads a list runs at once.</summary>
    private const int ParallelReads = 16;

    private readonly BlobContainerClient _container;
    private readonly JsonSerializerOptions _json;
    private readonly object _ensureLock = new();
    private Task? _ensure;

    public BlobJsonStore(string connectionString, string containerName, JsonSerializerOptions? json = null)
    {
        // No storage call here: the container is created the first time something has to write to it or list it (reads and deletes on a missing
        // container already answer "not there"). Creating every store's container at construction cost ~100 ms each, blocking a thread, on every restart.
        _container = new BlobContainerClient(connectionString, containerName);
        _json = json ?? DefaultSerializerOptions;
    }

    private async Task EnsureContainerAsync(CancellationToken cancellationToken)
    {
        Task pending;
        lock (_ensureLock)
        {
            pending = _ensure ??= _container.CreateIfNotExistsAsync(cancellationToken: CancellationToken.None);
        }

        try
        {
            await pending.ConfigureAwait(false);
        }
        catch
        {
            // A failed attempt must not be remembered: the next write or list tries again.
            lock (_ensureLock)
            {
                if (ReferenceEquals(_ensure, pending))
                {
                    _ensure = null;
                }
            }

            throw;
        }
    }

    public async Task<T?> GetAsync<T>(string name, CancellationToken cancellationToken = default)
    {
        var read = await GetVersionedAsync<T>(name, cancellationToken).ConfigureAwait(false);
        return read is null ? default : read.Value;
    }

    /// <summary>The document with the ETag it was read at, which a conditional write checks (see <see cref="TrySetIfVersionAsync{T}"/>).</summary>
    public async Task<VersionedDocument<T>?> GetVersionedAsync<T>(string name, CancellationToken cancellationToken = default)
    {
        var blob = _container.GetBlobClient(name);
        try
        {
            var response = await blob.DownloadContentAsync(cancellationToken).ConfigureAwait(false);
            var value = response.Value.Content.ToObjectFromJson<T>(_json);
            return value is null ? null : new VersionedDocument<T>(value, response.Value.Details.ETag.ToString());
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
        catch (JsonException)
        {
            // Matches every local repo's "corrupt file -> treat as absent, don't throw" behavior.
            return null;
        }
    }

    /// <summary>
    /// Writes the value unconditionally when <paramref name="version"/> is null (as SetAsync does), otherwise only if the blob still has that ETag. A refused write
    /// (412, or the blob is gone: 404) answers null and writes nothing.
    /// </summary>
    public async Task<string?> TrySetIfVersionAsync<T>(string name, T value, string? version, CancellationToken cancellationToken = default)
    {
        var conditions = version is null ? null : new BlobRequestConditions { IfMatch = new ETag(version) };
        try
        {
            var response = await UploadBytesAsync(name, SerializeToBytes(value), conditions, cancellationToken).ConfigureAwait(false);
            return response.Value.ETag.ToString();
        }
        catch (RequestFailedException ex) when (ex.Status is 404 or 412)
        {
            return null;
        }
    }

    // Both stores' "is it there?" (IDocumentStore and IBinaryStore name the same blob): a properties request, no content downloaded.
    public async Task<bool> ExistsAsync(string name, CancellationToken cancellationToken = default)
    {
        var response = await _container.GetBlobClient(name).ExistsAsync(cancellationToken).ConfigureAwait(false);
        return response.Value;
    }

    /// <summary>Writes a value, overwriting any existing blob under this name.</summary>
    public Task SetAsync<T>(string name, T value, CancellationToken cancellationToken = default) =>
        SetBytesAsync(name, SerializeToBytes(value), cancellationToken);

    /// <summary>
    /// Writes a value only if no blob already exists under this name - returns false (without
    /// writing) if one already does. The blob-storage equivalent of the local user repository's
    /// <c>File.Move(overwrite: false)</c> race guard against two concurrent registrations for the
    /// same email both succeeding.
    /// </summary>
    public async Task<bool> TrySetIfNotExistsAsync<T>(string name, T value, CancellationToken cancellationToken = default)
    {
        await EnsureContainerAsync(cancellationToken).ConfigureAwait(false);
        var blob = _container.GetBlobClient(name);
        using var stream = new MemoryStream(SerializeToBytes(value));
        try
        {
            await blob.UploadAsync(
                stream,
                new BlobUploadOptions { Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All } },
                cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            return false;
        }
    }

    public async Task<bool> DeleteAsync(string name, CancellationToken cancellationToken = default)
    {
        var response = await _container.GetBlobClient(name).DeleteIfExistsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return response.Value;
    }

    /// <summary>Every record in the container, deserialized - corrupt/unreadable blobs are
    /// silently skipped, matching the local repos' ListAsync behavior.</summary>
    public async IAsyncEnumerable<(string Name, T Value)> ListAsync<T>([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // One GET per blob is a network round trip each; read them a few at a time, not one after another (a store of thousands took many seconds).
        // Results keep the listing's order.
        var names = new List<string>();
        await foreach (var name in ListNamesAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(name);
        }

        using var limiter = new SemaphoreSlim(ParallelReads);
        var reads = names.Select(name => ReadLimitedAsync<T>(name, limiter, cancellationToken)).ToList();
        foreach (var read in reads)
        {
            var (name, value) = await read.ConfigureAwait(false);
            if (value is not null)
            {
                yield return (name, value);
            }
        }
    }

    private async Task<(string Name, T? Value)> ReadLimitedAsync<T>(string name, SemaphoreSlim limiter, CancellationToken cancellationToken)
    {
        await limiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return (name, await GetAsync<T>(name, cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            limiter.Release();
        }
    }

    /// <summary>Raw blob names, no deserialization - used where a repository needs to act on a
    /// name (e.g. deleting a matching blob) without necessarily materializing every value.</summary>
    public async IAsyncEnumerable<string> ListNamesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await EnsureContainerAsync(cancellationToken).ConfigureAwait(false);
        await foreach (var blobItem in _container.GetBlobsAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            yield return blobItem.Name;
        }
    }

    /// <summary>Blob names with their last-modified time, no content download - for callers that
    /// need to age-check blobs (e.g. orphan cleanup with a grace window).</summary>
    public async IAsyncEnumerable<(string Name, DateTimeOffset LastModified)> ListNamesWithModifiedAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await EnsureContainerAsync(cancellationToken).ConfigureAwait(false);
        await foreach (var blobItem in _container.GetBlobsAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            yield return (blobItem.Name, blobItem.Properties.LastModified ?? DateTimeOffset.MinValue);
        }
    }

    /// <summary>Blob names with their ETag (which changes on every write, unlike the one-second last-modified time), no content download - lets a caller
    /// keep its own copy of each record and re-read only the ones whose ETag changed.</summary>
    public async IAsyncEnumerable<(string Name, string Version)> ListNamesWithVersionAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await EnsureContainerAsync(cancellationToken).ConfigureAwait(false);
        await foreach (var blobItem in _container.GetBlobsAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            yield return (blobItem.Name, blobItem.Properties.ETag?.ToString() ?? blobItem.Properties.LastModified?.ToString("O") ?? string.Empty);
        }
    }

    public async Task<byte[]?> GetBytesAsync(string name, CancellationToken cancellationToken = default)
    {
        var blob = _container.GetBlobClient(name);
        try
        {
            var response = await blob.DownloadContentAsync(cancellationToken).ConfigureAwait(false);
            return response.Value.Content.ToArray();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task SetBytesAsync(string name, byte[] bytes, CancellationToken cancellationToken = default) =>
        await UploadBytesAsync(name, bytes, conditions: null, cancellationToken).ConfigureAwait(false);

    /// <summary>The one upload both plain and conditional writes go through; no conditions means overwrite, as SetBytesAsync always did.</summary>
    private async Task<Response<BlobContentInfo>> UploadBytesAsync(string name, byte[] bytes, BlobRequestConditions? conditions, CancellationToken cancellationToken)
    {
        await EnsureContainerAsync(cancellationToken).ConfigureAwait(false);
        var blob = _container.GetBlobClient(name);
        using var stream = new MemoryStream(bytes);
        return await blob.UploadAsync(stream, new BlobUploadOptions { Conditions = conditions }, cancellationToken).ConfigureAwait(false);
    }

    private byte[] SerializeToBytes<T>(T value) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, _json));
}
