/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Storage;

/// <summary>
/// A save refused because the stored document changed after it was read. The change must be read again and reapplied, never written over the newer document.
/// </summary>
public sealed class DocumentChangedException(string label, string id)
    : InvalidOperationException($"{label} {id} was changed elsewhere after it was read; read it again and reapply the change.")
{
    /// <summary>The kind of document (for example "Quiz").</summary>
    public string Label { get; } = label;

    /// <summary>The document's id.</summary>
    public string Id { get; } = id;
}
