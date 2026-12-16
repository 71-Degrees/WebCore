/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy.Tests;

public class LiveRefusalTests
{
    private static (string Name, Target Target, Options Options) Prod(params string[] args) =>
        ("prod", new Target("harbor", "rg-harbor", "https://www.harbor.example", "K", PreviewSlot: "preview"), new Options(["prod", .. args]));

    [Fact]
    public void ATargetWithoutAPreviewSlotIsNeverRefused()
    {
        var stage = ("stage", new Target("harbor", "rg-harbor", "https://stage.harbor.example", "K"), new Options(["swap", "stage"]));

        Assert.Null(DeployTool.LiveRefusal(stage, "swap"));
    }

    [Fact]
    public void SwapOnAPreviewSlotTargetIsRefusedWithoutLive()
    {
        var refusal = DeployTool.LiveRefusal(Prod(), "swap");

        Assert.NotNull(refusal);
        Assert.Contains("'swap' changes the LIVE SITE (https://www.harbor.example)", refusal);
        Assert.Contains("--live", refusal);
    }

    [Fact]
    public void SwapOnAPreviewSlotTargetRunsWithLive()
    {
        Assert.Null(DeployTool.LiveRefusal(Prod("--live"), "swap"));
    }
}
