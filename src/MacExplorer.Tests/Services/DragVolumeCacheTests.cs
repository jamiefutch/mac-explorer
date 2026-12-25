using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class DragVolumeCacheTests
{
    [Fact]
    public void SameVolumeIsNotCrossVolume()
    {
        var volumes = new FakeVolumeLocator(("/data/a.txt", "/"), ("/data/target", "/"));

        Assert.False(new DragVolumeCache(volumes).AnyCrossVolume(new[] { "/data/a.txt" }, "/data/target"));
    }

    [Fact]
    public void DifferentVolumeIsCrossVolume()
    {
        var volumes = new FakeVolumeLocator(("/data/a.txt", "/"), ("/Volumes/USB", "/Volumes/USB"));

        Assert.True(new DragVolumeCache(volumes).AnyCrossVolume(new[] { "/data/a.txt" }, "/Volumes/USB"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneItemFromAnotherVolumeMakesTheWholeSelectionCrossVolume(bool foreignFirst)
    {
        var volumes = new FakeVolumeLocator(("/data/a.txt", "/"), ("/Volumes/USB/b.txt", "/Volumes/USB"), ("/data/target", "/"));
        var sources = new[] { "/Volumes/USB/b.txt", "/data/a.txt" };

        Assert.True(new DragVolumeCache(volumes).AnyCrossVolume(foreignFirst ? sources : sources.Reverse(), "/data/target"));
    }

    [Fact]
    public void UnknownVolumesAreCrossVolumeSoNothingIsMoved()
    {
        var volumes = new FakeVolumeLocator(("/data/a.txt", "/"));
        var cache = new DragVolumeCache(volumes);

        Assert.True(cache.AnyCrossVolume(new[] { "/data/a.txt" }, "/unknown"));
        Assert.True(cache.AnyCrossVolume(new[] { "/unknown/b.txt" }, "/data/a.txt"));
        Assert.True(cache.AnyCrossVolume(new[] { "/unknown/b.txt" }, "/unknown/folder"));
    }

    [Theory]
    [InlineData("/unknown/b.txt", "/unknown")]
    [InlineData("/unknown/b.txt", "/unknown/")]
    [InlineData("/Volumes/USB", "/Volumes")]
    [InlineData("/a.txt", "/")]
    public void ItemsAlreadyInTheDestinationAreNeverCrossVolume(string source, string destination)
    {
        var volumes = new FakeVolumeLocator(("/Volumes/USB", "/Volumes/USB"), ("/Volumes", "/"));

        Assert.False(new DragVolumeCache(volumes).AnyCrossVolume(new[] { source }, destination));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SymbolicLinkSourceUsesTheVolumeOfItsParent(bool broken)
    {
        using var temp = new TemporaryDirectory();
        var target = Path.Combine(temp.Path, "elsewhere");
        if (!broken) Directory.CreateDirectory(target);
        var link = Path.Combine(temp.Path, "link");
        Directory.CreateSymbolicLink(link, target);
        var destination = temp.Folder("destination");
        var volumes = new FakeVolumeLocator((temp.Path, "/"), (destination, "/"), (link, "/Volumes/USB"));

        Assert.False(new DragVolumeCache(volumes).AnyCrossVolume(new[] { link }, destination));
    }

    [Fact]
    public void SymbolicLinkDestinationUsesTheVolumeItPointsTo()
    {
        using var temp = new TemporaryDirectory();
        var file = temp.File("a.txt");
        var link = Path.Combine(temp.Path, "link");
        Directory.CreateSymbolicLink(link, temp.Folder("elsewhere"));
        var volumes = new FakeVolumeLocator((temp.Path, "/"), (file, "/"), (link, "/Volumes/USB"));

        Assert.True(new DragVolumeCache(volumes).AnyCrossVolume(new[] { file }, link));
    }

    [Fact]
    public void LooksUpEachPathOnceUntilCleared()
    {
        var volumes = new FakeVolumeLocator(("/data/a.txt", "/"), ("/data/target", "/"));
        var cache = new DragVolumeCache(volumes);
        for (var i = 0; i < 5; i++) cache.AnyCrossVolume(new[] { "/data/a.txt" }, "/data/target");
        Assert.Equal(2, volumes.Lookups);

        cache.Clear();
        cache.AnyCrossVolume(new[] { "/data/a.txt" }, "/data/target");
        Assert.Equal(4, volumes.Lookups);
    }
}

public class VolumeLocatorTests
{
    [Fact]
    public void FindsTheMountPointAcrossFirmlinks()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses the macOS volume layout.");
        var locator = new VolumeLocator();

        Assert.Equal("/", locator.VolumeOf("/"));
        Assert.NotNull(locator.VolumeOf("/Users"));
        Assert.Equal(locator.VolumeOf("/Users"), locator.VolumeOf("/Applications"));
        Assert.NotEqual(locator.VolumeOf("/dev"), locator.VolumeOf("/Users"));
    }

    [Fact]
    public void MissingPathHasNoVolume()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses statfs.");
        using var temp = new TemporaryDirectory();

        Assert.Null(new VolumeLocator().VolumeOf(Path.Combine(temp.Path, "missing")));
    }
}

internal sealed class FakeVolumeLocator : IVolumeLocator
{
    private readonly Dictionary<string, string> _volumes;
    public FakeVolumeLocator(params (string Path, string Volume)[] volumes) =>
        _volumes = volumes.ToDictionary(entry => entry.Path, entry => entry.Volume);
    public int Lookups { get; private set; }
    public string? VolumeOf(string path)
    {
        Lookups++;
        return _volumes.GetValueOrDefault(path);
    }
}
