/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Storage;

/// <summary>
/// The storage version a document was read at (a blob ETag, or a hash of a file's bytes), kept on the object and never written into the document. Null for a document
/// that was not read from the store (a new one): its save is unconditional.
/// </summary>
public interface IStoredVersion
{
    string? StoredVersion { get; set; }
}
