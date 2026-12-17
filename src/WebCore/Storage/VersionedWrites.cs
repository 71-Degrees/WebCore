/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Storage;

/// <summary>Names a document for the error a refused save raises: its kind (the repository's label) and its id.</summary>
public sealed record DocumentLabel(string Kind, string Id);

/// <summary>
/// One read-change-save of a document: <paramref name="Read"/> loads it (null when there is none), <paramref name="Change"/> alters it and answers whether to save, and
/// <paramref name="Save"/> writes it.
/// </summary>
public sealed record DocumentUpdate<T>(Func<CancellationToken, Task<T?>> Read, Func<T, CancellationToken, Task<T>> Save, Func<T, Task<bool>> Change);

/// <summary>
/// The one place that knows the rule for saving a whole document: a document read from a versioned store is written only if it is still the version it was read at,
/// and a refused save is reported, never written over. Every repository over an <see cref="IDocumentStore"/> reads and saves through here.
/// </summary>
public static class VersionedWrites
{
    private const int UpdateAttempts = 3;

    /// <summary>The document, with its version kept on it when the store has versions; otherwise exactly <see cref="IKeyedDocumentStore.GetAsync{T}"/>.</summary>
    public static async Task<T?> GetAsync<T>(IDocumentStore store, string name, CancellationToken cancellationToken) where T : class
    {
        if (store is not IVersionedDocumentStore versioned || !typeof(IStoredVersion).IsAssignableFrom(typeof(T)))
        {
            return await store.GetAsync<T>(name, cancellationToken).ConfigureAwait(false);
        }

        var read = await versioned.GetVersionedAsync<T>(name, cancellationToken).ConfigureAwait(false);
        if (read is null)
        {
            return null;
        }

        if (read.Value is IStoredVersion stored)
        {
            stored.StoredVersion = read.Version;
        }

        return read.Value;
    }

    /// <summary>
    /// Writes the document. With a version kept on it, the write happens only if the stored document is still that version, and the new version is kept on it after the
    /// write; a document that has changed (or gone) throws <see cref="DocumentChangedException"/>. A new document has no version and is written as before.
    /// </summary>
    public static async Task SaveAsync<T>(IDocumentStore store, string name, T document, DocumentLabel label, CancellationToken cancellationToken) where T : class
    {
        if (store is not IVersionedDocumentStore versioned || document is not IStoredVersion stored)
        {
            await store.SetAsync(name, document, cancellationToken).ConfigureAwait(false);
            return;
        }

        var version = await versioned.TrySetIfVersionAsync(name, document, stored.StoredVersion, cancellationToken).ConfigureAwait(false);
        if (version is null)
        {
            throw new DocumentChangedException(label.Kind, label.Id);
        }

        stored.StoredVersion = version;
    }

    /// <summary>
    /// Reads, changes and saves a document. A save refused because someone else wrote in between is retried on a fresh read, so the change is reapplied to what is
    /// stored now and never written over it; the last attempt's refusal is thrown. False when there is no such document or the change answers false.
    /// </summary>
    public static async Task<bool> UpdateAsync<T>(DocumentUpdate<T> update, CancellationToken cancellationToken) where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await UpdateOnceAsync(update, cancellationToken).ConfigureAwait(false);
            }
            catch (DocumentChangedException) when (attempt < UpdateAttempts)
            {
                // Another save landed between the read and the write: read again and apply the change to that copy.
                continue;
            }
        }
    }

    private static async Task<bool> UpdateOnceAsync<T>(DocumentUpdate<T> update, CancellationToken cancellationToken) where T : class
    {
        if (await update.Read(cancellationToken).ConfigureAwait(false) is not { } document || !await update.Change(document).ConfigureAwait(false))
        {
            return false;
        }

        await update.Save(document, cancellationToken).ConfigureAwait(false);
        return true;
    }
}
