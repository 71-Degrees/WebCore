/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy.Tests;

public class JobPauseTests
{
    [Fact]
    public void AnAppWithoutTheEndpointIsNeverPaused()
    {
        Assert.False(DeployTool.ShouldPause(string.Empty, whatIf: false, noJobPause: false));
    }

    [Fact]
    public void AWhatIfRunDoesNotPause()
    {
        Assert.False(DeployTool.ShouldPause("/x", whatIf: true, noJobPause: false));
    }

    [Fact]
    public void NoJobPauseOptsOut()
    {
        Assert.False(DeployTool.ShouldPause("/x", whatIf: false, noJobPause: true));
    }

    [Fact]
    public void AnAppWithTheEndpointIsPausedOtherwise()
    {
        Assert.True(DeployTool.ShouldPause("/x", whatIf: false, noJobPause: false));
    }
}
