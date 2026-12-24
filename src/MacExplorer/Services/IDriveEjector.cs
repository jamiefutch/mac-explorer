using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public enum EjectOutcome { Succeeded, InUse, BusyHere, AlreadyEjecting, NotRemovable, TimedOut, Failed }

/// <summary><paramref name="Detail"/> names the blocking app for <see cref="EjectOutcome.InUse"/>, or describes a failure.</summary>
public sealed record EjectResult(EjectOutcome Outcome, string? Detail = null);

/// <summary>Lists every volume that goes away together with the ejected one.</summary>
public sealed class DriveEjectEventArgs(IReadOnlyList<VolumeInfo> volumes) : EventArgs
{
    public IReadOnlyList<VolumeInfo> Volumes { get; } = volumes;

    /// <summary>Set by a window that is still working with files on one of the volumes; nothing is ejected then.</summary>
    public bool IsBusy { get; set; }
    public bool Succeeded { get; set; }
}

/// <summary>Ejects drives on behalf of all windows. Call it on the UI thread; its events are raised there too.</summary>
public interface IDriveEjector
{
    event EventHandler<DriveEjectEventArgs>? Ejecting;

    /// <summary>Always follows <see cref="Ejecting"/>, after the volume monitor was refreshed.</summary>
    event EventHandler<DriveEjectEventArgs>? Finished;

    bool IsEjecting(string path);
    Task<EjectResult> EjectAsync(VolumeInfo volume);
}
