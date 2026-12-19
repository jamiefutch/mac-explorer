using Xunit;

namespace MacExplorer.Tests.Services;

public class AppVersionTests
{
    [Fact]
    public void GetDisplayVersionReturnsCurrentVersionWithoutBuildMetadata()
    {
        var version = App.GetDisplayVersion();
        Assert.Equal("1.0.3", version);
        Assert.DoesNotContain('+', version);
    }

    [Fact]
    public void FormatAboutMessageIncludesVersionAndDescription()
    {
        var message = App.FormatAboutMessage("1.0.3");
        Assert.Equal("Mac Explorer\nVersion 1.0.3\nA keyboard-friendly, dual-pane file manager.", message);
    }
}
