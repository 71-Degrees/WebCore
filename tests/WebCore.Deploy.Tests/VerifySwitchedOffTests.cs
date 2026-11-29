/*
 * ---------------------------------------------------------------------------
 * Copyright © 2026 71 Degrees. All rights reserved.
 * ---------------------------------------------------------------------------
 */

namespace WebCore.Deploy.Tests;

/// <summary>
/// A feature the site switched off for missing configuration (emailed codes with no mail provider) is a warning at every verify, so a deploy cannot leave it
/// unnoticed until a visitor finds the dead form.
/// </summary>
public class VerifySwitchedOffTests
{
    [Fact]
    public void EachSwitchedOffFeature_IsOneWarning()
    {
        var outcomes = VerifyCommands.SwitchedOff("""{"version":"1.0.0","off":["emailed codes: set Email:AzureConnectionString and Email:FromEmail","cover text"]}""");

        Assert.Equal(2, outcomes.Count);
        Assert.All(outcomes, o => Assert.Equal(VerifyResult.Warn, o.Result));
        Assert.Equal("emailed codes: set Email:AzureConnectionString and Email:FromEmail", outcomes[0].Detail);
    }

    [Theory]
    [InlineData("""{"version":"1.0.0"}""")]
    [InlineData("""{"version":"1.0.0","off":[]}""")]
    [InlineData("""{"version":"1.0.0","off":"emailed codes"}""")]
    [InlineData("[1,2]")]
    [InlineData("<html>stopped</html>")]
    public void NothingSwitchedOff_OrNoUsableAnswer_GivesNoWarning(string body) => Assert.Empty(VerifyCommands.SwitchedOff(body));
}
