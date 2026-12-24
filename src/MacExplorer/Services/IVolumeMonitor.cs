using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>How a volume can be detached; <see cref="None"/> means it cannot.</summary>
public enum DriveEjection { None, DiskutilEject, DiskutilUnmount, Umount }

/// <summary>A mounted volume the user can browse. Volumes on the same physical or synthesized disk share <paramref name="Disk"/>.</summary>
public record VolumeInfo(string Name, string Path, long? FreeBytes = null,
    DriveEjection Ejection = DriveEjection.None, string? Disk = null);

/// <summary>Tracks external drives, disk images, and network shares as they are attached and ejected.</summary>
public interface IVolumeMonitor
{
    /// <summary>The latest immutable snapshot; reading it never blocks.</summary>
    IReadOnlyList<VolumeInfo> Volumes { get; }

    /// <summary>Raised on a background thread after <see cref="Volumes"/> changes, including free space.</summary>
    event EventHandler? Changed;

    /// <summary>Reads the volumes now; <see cref="Volumes"/> is current when the task completes.</summary>
    Task RefreshAsync();
}
