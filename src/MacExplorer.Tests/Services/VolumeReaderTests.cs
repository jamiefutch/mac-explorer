using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class VolumeReaderTests
{
    [Fact]
    public void MacVolumesKeepOnlyBrowsableDirectChildrenOfVolumes()
    {
        var volumes = VolumeReader.MacVolumes(new[]
        {
            ("/", 0u), ("/dev", 0u), ("/System/Volumes/Data", 0u), ("/Volumes", 0u), ("/VolumesX/USB", 0u),
            ("/Volumes/.timemachine/x", 0u), ("/Volumes/.hidden", 0u), ("/Volumes/USB/nested", 0u),
            ("/Volumes/Recovery", VolumeReader.DontBrowse | 1u),
            ("/Volumes/usb", 1u), ("/Volumes/My Drive", 0u), ("/Volumes/Öffentlich 写真", 0u), ("/Volumes/My Drive", 0u), ("/Volumes/USB", 0u)
        });

        Assert.Equal(new[] { "My Drive", "USB", "usb", "Öffentlich 写真" }, volumes.Select(volume => volume.Name));
        Assert.All(volumes, volume => Assert.Equal("/Volumes/" + volume.Name, volume.Path));
    }

    [Fact]
    public void LinuxVolumesKeepOneOrTwoLevelsBelowMediaRoots()
    {
        var volumes = VolumeReader.LinuxVolumes(new[]
        {
            "/", "/home", "/media", "/mnt/disk", "/mediax/disk", "/run/user/1000", "/media/me/USB/nested",
            "/run/media/me/My Écran", "/media/me/USB", "/media/cdrom"
        });

        Assert.Equal(new VolumeInfo[]
        {
            new("cdrom", "/media/cdrom"), new("My Écran", "/run/media/me/My Écran"), new("USB", "/media/me/USB")
        }, volumes);
    }

    [Fact]
    public void WindowsVolumesSkipSystemAndUnreadyDrivesWithoutProbingNetworkDrives()
    {
        var volumes = VolumeReader.WindowsVolumes(new (string, DriveType, Func<bool>)[]
        {
            (@"Z:\", DriveType.Network, () => throw new InvalidOperationException("network drives must not be probed")),
            (@"C:\", DriveType.Fixed, () => true),
            (@"D:\", DriveType.CDRom, () => false),
            (@"E:\", DriveType.Removable, () => true)
        }, @"c:\");

        Assert.Equal(new VolumeInfo[] { new(@"E:\", @"E:\"), new(@"Z:\", @"Z:\") }, volumes);
    }

    [Fact]
    public void ParsesDarwinStatfsRecords()
    {
        // Literal offsets on purpose: they are Darwin's ABI, not an implementation detail.
        var buffer = new byte[2168 * 3 + 100];
        Array.Fill(buffer, (byte)0xEE);
        void Write(int index, string path, uint flags)
        {
            var record = buffer.AsSpan(index * 2168, 2168);
            BinaryPrimitives.WriteUInt32LittleEndian(record[64..], flags);
            var length = Encoding.UTF8.GetBytes(path, record[88..]);
            if (length < 1024) record[88 + length] = 0;
        }
        var unterminated = "/" + new string('x', 1023);
        Write(0, "/", 0x4001);
        Write(1, "/Volumes/Öffentlich 写真", 0x00100000);
        Write(2, unterminated, 0);

        Assert.Equal(new[] { ("/", 0x4001u), ("/Volumes/Öffentlich 写真", 0x00100000u), (unterminated, 0u) },
            VolumeReader.ParseStatfs(buffer));
        Assert.Empty(VolumeReader.ParseStatfs(default));
    }

    [Fact]
    public void LiveReaderReturnsDistinctNamedAbsolutePaths()
    {
        var volumes = VolumeReader.Read();

        Assert.All(volumes, volume =>
        {
            Assert.NotEmpty(volume.Name);
            Assert.True(Path.IsPathFullyQualified(volume.Path));
        });
        Assert.Equal(volumes.Count, volumes.Select(volume => volume.Path).Distinct().Count());
    }
}
