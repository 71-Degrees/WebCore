/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy.Tests;

public sealed class QuickRefusalTests
{
    [Fact]
    public void QuickIsRefusedForAnAppThatIsNotPreLaunch()
    {
        Assert.NotNull(DeployTool.QuickRefusal(new DeployConfig()));
    }

    [Fact]
    public void QuickIsAllowedForAPreLaunchApp()
    {
        Assert.Null(DeployTool.QuickRefusal(new DeployConfig { PreLaunch = true }));
    }
}
