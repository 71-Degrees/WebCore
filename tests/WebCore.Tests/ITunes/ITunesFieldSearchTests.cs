/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using WebCore.ITunes;

namespace WebCore.Tests.ITunes;

/// <summary>The search URL a two-box album search builds: one attribute per call, and the combined words when both boxes are filled.</summary>
public class ITunesFieldSearchTests
{
    [Fact]
    public void AnArtistOnly_SearchesTheArtistField()
    {
        var url = ITunesCatalogClient.FieldSearchUrl("Rush", "");

        Assert.NotNull(url);
        Assert.Contains("attribute=artistTerm", url);
        Assert.Contains("term=Rush", url);
        Assert.Contains("media=music", url);
    }

    [Fact]
    public void ATitleOnly_SearchesTheAlbumField()
    {
        var url = ITunesCatalogClient.FieldSearchUrl("", "Moving Pictures");

        Assert.NotNull(url);
        Assert.Contains("attribute=albumTerm", url);
        Assert.Contains("term=Moving%20Pictures", url);
    }

    [Fact]
    public void BothBoxes_SearchTheCombinedWordsWithoutAnAttribute()
    {
        var url = ITunesCatalogClient.FieldSearchUrl("Rush", "Moving Pictures");

        Assert.Equal("https://itunes.apple.com/search?term=Rush%20Moving%20Pictures&entity=album&limit=25", url);
        Assert.DoesNotContain("attribute=", url);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("", "  ")]
    [InlineData(" \t ", " \n ")]
    public void BothBoxesBlank_HaveNoSearch(string artist, string title)
    {
        Assert.Null(ITunesCatalogClient.FieldSearchUrl(artist, title));
    }

    [Fact]
    public void SurroundingSpaces_AreTrimmedFromTheTerm()
    {
        var url = ITunesCatalogClient.FieldSearchUrl(" Rush ", "");

        Assert.NotNull(url);
        Assert.Contains("term=Rush&", url);
    }
}
