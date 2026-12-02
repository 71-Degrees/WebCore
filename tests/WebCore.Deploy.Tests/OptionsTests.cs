/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy.Tests;

public sealed class OptionsTests
{
    [Fact]
    public void WithFlagsAddsTheMissingFlagsAndKeepsTheWordsAndValues()
    {
        var original = new Options(["stage", "--url", "https://x", "--wait", "45"]);

        var copy = original.WithFlags("--build", "--quick");

        Assert.True(copy.Flag("--build"));
        Assert.True(copy.Flag("--quick"));
        Assert.Equal("https://x", copy.Value("--url"));
        Assert.Equal(45, copy.IntValue("--wait"));
        Assert.Equal(new[] { "stage", "https://x", "45" }, copy.Words);
        Assert.False(original.Flag("--build"));
    }

    [Fact]
    public void WithFlagsDoesNotRepeatAFlagThatIsAlreadyPresent()
    {
        var copy = new Options(["prod", "--build"]).WithFlags("--BUILD", "--build", "--quick");

        Assert.True(copy.Flag("--build"));
        Assert.True(copy.Flag("--quick"));
        Assert.Equal(new[] { "prod" }, copy.Words);    }

    [Fact]
    public void WithFlagsKeepsTheExtensions()
    {
        var extensions = new DeployExtensions();

        Assert.Same(extensions, new Options(["stage"], extensions).WithFlags("--quick").Extensions);
    }
}
