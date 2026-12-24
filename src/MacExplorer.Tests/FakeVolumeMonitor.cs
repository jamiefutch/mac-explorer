using System;
using System.Collections.Generic;
using System.Linq;
using MacExplorer.Services;

namespace MacExplorer.Tests;

/// <summary>Attaches and ejects drives on the calling thread, without touching real mounts.</summary>
internal sealed class FakeVolumeMonitor : IVolumeMonitor
{
    public IReadOnlyList<VolumeInfo> Volumes { get; private set; }
    public event EventHandler? Changed;
    public bool HasSubscribers => Changed is not null;

    public FakeVolumeMonitor(params string[] paths) => Volumes = Create(paths);
    public void Set(params string[] paths)
    {
        Volumes = Create(paths);
        Changed?.Invoke(this, EventArgs.Empty);
    }
    private static VolumeInfo[] Create(string[] paths) => paths
        .Select(path => new VolumeInfo(System.IO.Path.GetFileName(path), path))
        .OrderBy(volume => volume.Name, StringComparer.OrdinalIgnoreCase).ToArray();
}
