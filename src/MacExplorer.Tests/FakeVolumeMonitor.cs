using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Services;

namespace MacExplorer.Tests;

/// <summary>Attaches and ejects drives on the calling thread, without touching real mounts.</summary>
internal sealed class FakeVolumeMonitor : IVolumeMonitor
{
    public IReadOnlyList<VolumeInfo> Volumes { get; private set; }
    public event EventHandler? Changed;
    public bool HasSubscribers => Changed is not null;

    public FakeVolumeMonitor(params string[] paths) => Volumes = Create(paths);
    public Action? Refreshing { get; set; }
    public void Set(params string[] paths) => SetVolumes(Create(paths));
    public void SetVolumes(params VolumeInfo[] volumes)
    {
        Volumes = volumes;
        Changed?.Invoke(this, EventArgs.Empty);
    }
    public Task RefreshAsync()
    {
        Refreshing?.Invoke();
        return Task.CompletedTask;
    }
    private static VolumeInfo[] Create(string[] paths) => paths
        .Select(path => new VolumeInfo(System.IO.Path.GetFileName(path), path))
        .OrderBy(volume => volume.Name, StringComparer.OrdinalIgnoreCase).ToArray();
}
