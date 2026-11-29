/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */
using WebCore.Caching;
using WebCore.Storage;

namespace WebCore.Tests.Storage;

/// <summary>"Is it there?" is answered without reading the file, through the counting wrapper every app puts around its stores.</summary>
public sealed class FileBinaryStoreExistsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "binary-exists-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task ExistsAsync_IsTrueForAStoredFile_AndFalseForAMissingOne()
    {
        var store = StorageCalls.Wrap<IBinaryStore>(new FileBinaryStore(_folder));
        await store.SetBytesAsync("cover.jpg", [1, 2, 3]);

        Assert.True(await store.ExistsAsync("cover.jpg"));
        Assert.False(await store.ExistsAsync("missing.jpg"));
    }

    [Fact]
    public async Task ExistsAsync_OnAFolderNeverWritten_IsFalse() =>
        Assert.False(await new FileBinaryStore(_folder).ExistsAsync("cover.jpg"));
}
