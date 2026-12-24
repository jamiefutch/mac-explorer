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
        var volumes = VolumeReader.MacVolumes(new (string Path, uint Flags)[]
        {
            ("/", 0u), ("/dev", 0u), ("/System/Volumes/Data", 0u), ("/Volumes", 0u), ("/VolumesX/USB", 0u),
            ("/Volumes/.timemachine/x", 0u), ("/Volumes/.hidden", 0u), ("/Volumes/USB/nested", 0u),
            ("/Volumes/Recovery", VolumeReader.DontBrowse | 1u),
            ("/Volumes/usb", 1u), ("/Volumes/My Drive", 0u), ("/Volumes/Öffentlich 写真", 0u), ("/Volumes/My Drive", 0u), ("/Volumes/USB", 0u)
        }.Select(mount => new VolumeReader.MacMount(mount.Path, string.Empty, mount.Flags, null)).ToArray());

        Assert.Equal(new[] { "My Drive", "USB", "usb", "Öffentlich 写真" }, volumes.Select(volume => volume.Name));
        Assert.All(volumes, volume => Assert.Equal("/Volumes/" + volume.Name, volume.Path));
    }

    [Fact]
    public void MacVolumesChooseEjectionFromTheMountSource()
    {
        const uint local = 0x1000;
        var volumes = VolumeReader.MacVolumes(new VolumeReader.MacMount[]
        {
            new("/", "/dev/disk3s1s1", local, 1), new("/Volumes/Data", "/dev/disk3s7", local, 2),
            new("/Volumes/Fallback", "", 0, null), new("/Volumes/Share", "//me@server/share", 0, 3),
            new("/Volumes/USB", "/dev/disk30s1", local, 4), new("/Volumes/Fuse", "ntfs-3g", local, 5)
        });

        // Free space of disks is measured later: the mount table only has a stale copy.
        Assert.Equal(new VolumeInfo[]
        {
            new("Data", "/Volumes/Data", null, DriveEjection.None, "disk3"),
            new("Fallback", "/Volumes/Fallback"),
            new("Fuse", "/Volumes/Fuse", 5, DriveEjection.DiskutilUnmount),
            new("Share", "/Volumes/Share", 3, DriveEjection.DiskutilUnmount),
            new("USB", "/Volumes/USB", null, DriveEjection.DiskutilEject, "disk30")
        }, volumes);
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
            new("cdrom", "/media/cdrom", Ejection: DriveEjection.Umount),
            new("My Écran", "/run/media/me/My Écran", Ejection: DriveEjection.Umount),
            new("USB", "/media/me/USB", Ejection: DriveEjection.Umount)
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
        var buffer = new byte[2168 * 4 + 100];
        Array.Fill(buffer, (byte)0xEE);
        void Write(int index, string path, string source, uint flags, uint blockSize, ulong blocks, ulong available)
        {
            var record = buffer.AsSpan(index * 2168, 2168);
            BinaryPrimitives.WriteUInt32LittleEndian(record, blockSize);
            BinaryPrimitives.WriteUInt64LittleEndian(record[8..], blocks);
            BinaryPrimitives.WriteUInt64LittleEndian(record[24..], available);
            BinaryPrimitives.WriteUInt32LittleEndian(record[64..], flags);
            foreach (var (text, offset) in new[] { (path, 88), (source, 1112) })
            {
                var length = Encoding.UTF8.GetBytes(text, record[offset..]);
                if (length < 1024) record[offset + length] = 0;
            }
        }
        var unterminated = "/" + new string('x', 1023);
        Write(0, "/", "/dev/disk3s1s1", 0x4001, 4096, 1000, 250);
        Write(1, "/Volumes/Öffentlich 写真", "//me@server/写真", 0x00100000, 1024, ulong.MaxValue, 1UL << 50);
        Write(2, unterminated, unterminated, 0, 4096, 0, 250);
        Write(3, "/Volumes/Odd", "", 0, uint.MaxValue, 1, ulong.MaxValue);

        Assert.Equal(new VolumeReader.MacMount[]
        {
            new("/", "/dev/disk3s1s1", 0x4001, 1_024_000),
            new("/Volumes/Öffentlich 写真", "//me@server/写真", 0x00100000, 1L << 60),
            new(unterminated, unterminated, 0, null),
            new("/Volumes/Odd", "", 0, null)
        }, VolumeReader.ParseStatfs(buffer));
        Assert.Empty(VolumeReader.ParseStatfs(default));
    }

    [Fact]
    public void LiveReaderReturnsDistinctNamedAbsolutePaths()
    {
        var volumes = VolumeReader.CreateReader()();

        Assert.All(volumes, volume =>
        {
            Assert.NotEmpty(volume.Name);
            Assert.True(Path.IsPathFullyQualified(volume.Path));
        });
        Assert.Equal(volumes.Count, volumes.Select(volume => volume.Path).Distinct().Count());
    }
}
