/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

using WebCore.Hosting.Security;

namespace WebCore.Hosting.Tests;

/// <summary>Scanner names count only as a path's first segment: deeper segments are an app's own values (a random game code, a slug), which may start like one by chance.</summary>
public class ProbePathsTests
{
    [Theory]
    [InlineData("/play/PMAX7K")]
    [InlineData("/tv/SOLR42")]
    [InlineData("/host/session/PMA234")]
    [InlineData("/venues/vendor-night")]
    [InlineData("/quizzes/administrators-choice")]
    public void AScannerNameDeeperInThePath_IsNotAProbe(string path) => Assert.False(ProbePaths.IsProbe(path));

    [Theory]
    [InlineData("/pma/index")]
    [InlineData("/vendor/phpunit/phpunit/src/Util/PHP/eval-stdin")]
    [InlineData("/wp-admin/setup")]
    [InlineData("/phpmyadmin")]
    [InlineData("/play/.git/config")]
    [InlineData("/assets/old.php")]
    public void AScannerNameFirst_ADotSegmentAnywhere_OrAScriptExtension_IsAProbe(string path) => Assert.True(ProbePaths.IsProbe(path));

    [Theory]
    [InlineData("/account/account/login")]
    [InlineData("/_framework/js/_framework/js/avatar.js")]
    [InlineData("/js/js/_framework/text-fit.js")]
    [InlineData("/JS/lib/js/x.js")]
    public void TheFirstSegmentComingBackLater_IsARelativeLinkLoop(string path) => Assert.True(ProbePaths.IsProbe(path));

    [Theory]
    [InlineData("/_framework/blazor.web.js")]
    [InlineData("/js/avatar.js")]
    [InlineData("/lib/leaflet/images/marker-icon.png")]
    [InlineData("/account/login")]
    [InlineData("/quizzes/edit/quizzes-of-the-week")]
    [InlineData("/play")]
    public void APathThatDoesNotRepeatItsFirstSegment_IsNotALoop(string path) => Assert.False(ProbePaths.IsProbe(path));
}
