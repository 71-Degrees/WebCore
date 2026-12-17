/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Storage;

/// <summary>A document with the storage version it was read at.</summary>
public sealed record VersionedDocument<T>(T Value, string Version);

/// <summary>
/// A store that can say which version a document was read at, and write it only if the stored document is still that version. A store without this keeps
/// the last-write-wins behaviour of <see cref="IKeyedDocumentStore.SetAsync{T}"/>.
/// </summary>
public interface IVersionedDocumentStore
{
    /// <summary>The document with its version, or null when absent or unreadable (exactly as GetAsync answers).</summary>
    Task<VersionedDocument<T>?> GetVersionedAsync<T>(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes the document when <paramref name="version"/> is null (unconditionally, as SetAsync) or when the stored document is still that version. Returns the new
    /// version, or null when refused because the stored document changed or is gone; nothing is written then.
    /// </summary>
    Task<string?> TrySetIfVersionAsync<T>(string name, T value, string? version, CancellationToken cancellationToken = default);
}
