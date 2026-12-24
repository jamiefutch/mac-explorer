using System;
using System.Collections.Generic;

namespace MacExplorer.Services;

/// <summary>A mounted volume the user can browse.</summary>
public record VolumeInfo(string Name, string Path);

/// <summary>Tracks external drives, disk images, and network shares as they are attached and ejected.</summary>
public interface IVolumeMonitor
{
    /// <summary>The latest immutable snapshot; reading it never blocks.</summary>
    IReadOnlyList<VolumeInfo> Volumes { get; }

    /// <summary>Raised on a background thread after <see cref="Volumes"/> changes.</summary>
    event EventHandler? Changed;
}
