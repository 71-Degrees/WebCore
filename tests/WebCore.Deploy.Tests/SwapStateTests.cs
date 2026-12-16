/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy.Tests;

public class SwapStateTests
{
    private static readonly DateTimeOffset Earlier = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ASwapMakesTheSlotsBuildLiveAndTheLiveBuildThePreviousOneOnTheSlot()
    {
        var state = new DeployState();
        state.Current["prod"] = new DeployedBuild("v1", "old.zip", Earlier);
        state.Current["prod-preview"] = new DeployedBuild("v2", "new.zip", Earlier);

        DeployTool.SwapState(state, "prod", "prod-preview", "v2", Now);

        Assert.Equal(new DeployedBuild("v2", "new.zip", Now), state.Current["prod"]);
        Assert.Equal(new DeployedBuild("v1", "old.zip", Earlier), state.Previous["prod"]);
        Assert.Equal(new DeployedBuild("v1", "old.zip", Earlier), state.Current["prod-preview"]);
    }

    [Fact]
    public void ASlotFilledFromAnotherMachineIsRecordedByVersionWithNoZip()
    {
        var state = new DeployState();
        state.Current["prod"] = new DeployedBuild("v1", "old.zip", Earlier);

        DeployTool.SwapState(state, "prod", "prod-preview", "v2", Now);

        Assert.Equal(new DeployedBuild("v2", string.Empty, Now), state.Current["prod"]);
        Assert.Equal("v1", state.Current["prod-preview"].Version);
    }

    [Fact]
    public void ASwapWithNothingRecordedAsLiveRemovesTheSlotsEntry()
    {
        var state = new DeployState();
        state.Current["prod-preview"] = new DeployedBuild("v2", "new.zip", Earlier);

        DeployTool.SwapState(state, "prod", "prod-preview", "v2", Now);

        Assert.False(state.Current.ContainsKey("prod-preview"));
        Assert.Equal(new DeployedBuild("v2", "new.zip", Now), state.Current["prod"]);
    }

    [Fact]
    public void ThePreviewTargetIsTheSlotsOwnAddressAndNoLongerAPreview()
    {
        var target = new Target("harbor", "rg-harbor", "https://www.harbor.example", "K", PreviewSlot: "preview");

        var preview = target.PreviewTarget();

        Assert.Equal("https://harbor-preview.azurewebsites.net", preview.Url);
        Assert.Equal("preview", preview.Slot);
        Assert.Null(preview.PreviewSlot);
        Assert.Equal("harbor-preview.scm.azurewebsites.net", preview.ScmHost);
        Assert.Equal(" --slot preview", preview.SlotArgument);
    }

    [Fact]
    public void TheProductionSlotKeepsTheAppsOwnKuduHostAndNoSlotArgument()
    {
        var target = new Target("harbor", "rg-harbor", "https://www.harbor.example", "K", PreviewSlot: "preview");

        Assert.Equal("harbor.scm.azurewebsites.net", target.ScmHost);
        Assert.Equal(string.Empty, target.SlotArgument);
    }
}
