using System;
using System.IO;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class MacApplicationIconHelperTests
{
    [Fact]
    public void ShouldOverrideDockIcon_ReturnsFalse_WhenPackagedWithAssetsCar()
    {
        var temp = Directory.CreateTempSubdirectory("mac-explorer-bundle-");
        try
        {
            var macOsDir = Path.Combine(temp.FullName, "MacExplorer.app", "Contents", "MacOS");
            var resourcesDir = Path.Combine(temp.FullName, "MacExplorer.app", "Contents", "Resources");
            Directory.CreateDirectory(macOsDir);
            Directory.CreateDirectory(resourcesDir);
            File.WriteAllBytes(Path.Combine(resourcesDir, "Assets.car"), new byte[] { 1 });

            Assert.False(MacApplicationIconHelper.ShouldOverrideDockIcon(macOsDir + Path.DirectorySeparatorChar));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void ShouldOverrideDockIcon_ReturnsFalse_WhenPackagedWithIcns()
    {
        var temp = Directory.CreateTempSubdirectory("mac-explorer-bundle-");
        try
        {
            var macOsDir = Path.Combine(temp.FullName, "MacExplorer.app", "Contents", "MacOS");
            var resourcesDir = Path.Combine(temp.FullName, "MacExplorer.app", "Contents", "Resources");
            Directory.CreateDirectory(macOsDir);
            Directory.CreateDirectory(resourcesDir);
            File.WriteAllBytes(Path.Combine(resourcesDir, "MacExplorer.icns"), new byte[] { 1 });

            Assert.False(MacApplicationIconHelper.ShouldOverrideDockIcon(macOsDir));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void ShouldOverrideDockIcon_ReturnsTrue_WhenUnbundled()
    {
        var temp = Directory.CreateTempSubdirectory("mac-explorer-unbundled-");
        try
        {
            var binDir = Path.Combine(temp.FullName, "bin", "Debug", "net10.0");
            Directory.CreateDirectory(binDir);

            Assert.True(MacApplicationIconHelper.ShouldOverrideDockIcon(binDir + Path.DirectorySeparatorChar));
            Assert.True(MacApplicationIconHelper.ShouldOverrideDockIcon(string.Empty));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
