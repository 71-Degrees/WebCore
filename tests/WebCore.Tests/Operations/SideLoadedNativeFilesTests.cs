/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using WebCore.Operations;

namespace WebCore.Tests.Operations;

public class SideLoadedNativeFilesTests
{
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly SideFile Onnx = new("libonnxruntime.so", Hash, SideLoadedNativeFiles.HomePathFor("libonnxruntime.so", Hash));

    [Fact]
    public void SerializeThenParseGivesTheSameFiles()
    {
        var json = SideLoadedNativeFiles.Serialize([Onnx]);

        Assert.Equal([Onnx], SideLoadedNativeFiles.Parse(json));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    public void AnUnreadableManifestListsNothing(string json)
    {
        Assert.Empty(SideLoadedNativeFiles.Parse(json));
    }

    [Fact]
    public void PathForFindsTheLibraryByItsShortName()
    {
        var path = SideLoadedNativeFiles.PathFor([Onnx], "onnxruntime", "/home");

        Assert.Equal(Path.Combine("/home", "site", "native", Hash[..16], "libonnxruntime.so"), path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void PathForIsNullWithoutAHomeFolder(string? home)
    {
        Assert.Null(SideLoadedNativeFiles.PathFor([Onnx], "onnxruntime", home));
    }

    [Fact]
    public void PathForIsNullForALibraryWithNoSideFile()
    {
        Assert.Null(SideLoadedNativeFiles.PathFor([Onnx], "sqlite3", "/home"));
    }

    [Fact]
    public void HomePathUsesTheFirstSixteenHexCharacters()
    {
        Assert.Equal("site/native/0123456789abcdef/libx.so", SideLoadedNativeFiles.HomePathFor("libx.so", Hash));
    }
}
