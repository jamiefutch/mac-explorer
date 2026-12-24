using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace MacExplorer.Services;

/// <summary>Ejects drives with the operating system's own tools, never by force.</summary>
public sealed partial class DriveEjector : IDriveEjector
{
    private const string Diskutil = "/usr/sbin/diskutil";
    private readonly IVolumeMonitor _monitor;
    private readonly IArchiveProcessRunner _runner;
    private readonly TimeSpan _timeout;
    private readonly HashSet<string> _active = new(PathSafety.Comparer);

    public event EventHandler<DriveEjectEventArgs>? Ejecting;
    public event EventHandler<DriveEjectEventArgs>? Finished;

    public DriveEjector(IVolumeMonitor monitor, IArchiveProcessRunner runner) : this(monitor, runner, TimeSpan.FromSeconds(60)) { }

    internal DriveEjector(IVolumeMonitor monitor, IArchiveProcessRunner runner, TimeSpan timeout)
    {
        _monitor = monitor;
        _runner = runner;
        _timeout = timeout;
    }

    public bool IsEjecting(string path) => _active.Contains(path);

    public async Task<EjectResult> EjectAsync(VolumeInfo volume)
    {
        if (IsEjecting(volume.Path)) return new(EjectOutcome.AlreadyEjecting);
        if (volume.Ejection == DriveEjection.None) return new(EjectOutcome.NotRemovable);
        var args = new DriveEjectEventArgs(_monitor.Volumes
            .Where(other => volume.Disk is not null && other.Disk == volume.Disk && other.Path != volume.Path)
            .Prepend(volume).ToArray());
        foreach (var item in args.Volumes) _active.Add(item.Path);
        var result = new EjectResult(EjectOutcome.BusyHere);
        try
        {
            Raise(Ejecting, args);
            if (!args.IsBusy) result = await RunAsync(volume);
        }
        catch (OperationCanceledException) { result = new(EjectOutcome.TimedOut); }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to eject {Path}", volume.Path);
            result = new(EjectOutcome.Failed, ex.Message);
        }
        finally
        {
            try { await _monitor.RefreshAsync(); }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Unable to refresh volumes after ejecting"); }
            args.Succeeded = result.Outcome == EjectOutcome.Succeeded;
            Raise(Finished, args);
            foreach (var item in args.Volumes) _active.Remove(item.Path);
        }
        return result;
    }

    // One failing window must not leave the others without their notification.
    private void Raise(EventHandler<DriveEjectEventArgs>? handlers, DriveEjectEventArgs args)
    {
        foreach (var handler in handlers?.GetInvocationList().Cast<EventHandler<DriveEjectEventArgs>>() ?? [])
        {
            try { handler(this, args); }
            catch (Exception ex) { Serilog.Log.Error(ex, "Drive eject observer failed"); }
        }
    }

    private async Task<EjectResult> RunAsync(VolumeInfo volume)
    {
        using var timeout = new CancellationTokenSource(_timeout);
        if (volume.Ejection == DriveEjection.DiskutilEject)
        {
            var info = await _runner.RunAsync(Diskutil, ["info", "-plist", volume.Path], null, timeout.Token);
            if (info.ExitCode != 0) return Failure(volume, info);
            // Ejecting an internal disk would only unmount it, and it could not be reattached by plugging it in again.
            if (IsInternal(info.StandardOutput)) return new(EjectOutcome.NotRemovable);
        }
        var result = await (volume.Ejection switch
        {
            DriveEjection.DiskutilEject => _runner.RunAsync(Diskutil, ["eject", volume.Path], null, timeout.Token),
            DriveEjection.DiskutilUnmount => _runner.RunAsync(Diskutil, ["unmount", volume.Path], null, timeout.Token),
            _ => _runner.RunAsync("/usr/bin/env", ["LC_ALL=C", "umount", volume.Path], null, timeout.Token)
        });
        return result.ExitCode == 0 ? new(EjectOutcome.Succeeded) : Failure(volume, result);
    }

    private static bool IsInternal(string plist)
    {
        // The property list names a DTD on the web, which must not be fetched.
        using var reader = XmlReader.Create(new StringReader(plist),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var values = XDocument.Load(reader).Root?.Element("dict")
            ?? throw new InvalidDataException("diskutil returned no information about the drive.");
        return IsTrue("Internal") && !IsTrue("RemovableMediaOrExternalDevice");

        bool IsTrue(string key) => values.Elements("key").FirstOrDefault(element => element.Value == key)
            ?.ElementsAfterSelf().FirstOrDefault()?.Name == "true";
    }

    private static EjectResult Failure(VolumeInfo volume, ArchiveProcessResult result)
    {
        var output = $"{result.StandardOutput}\n{result.StandardError}";
        Serilog.Log.Warning("Ejecting {Path} failed with exit code {ExitCode}: {Output}", volume.Path, result.ExitCode, output);
        if (Dissenter().Match(output) is { Success: true } dissenter)
        {
            var app = Path.GetFileName(dissenter.Groups[2].Value.Trim());
            return new(EjectOutcome.InUse, dissenter.Groups[1].Value switch
            {
                "0" => null,
                var id when id == Environment.ProcessId.ToString() => "Mac Explorer",
                _ => app.Length > 0 ? app : null
            });
        }
        if (new[] { "dissented by", "could not be unmounted", "is busy" }
            .Any(text => output.Contains(text, StringComparison.OrdinalIgnoreCase))) return new(EjectOutcome.InUse);
        return new(EjectOutcome.Failed, output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault() ?? $"exit code {result.ExitCode}");
    }

    [GeneratedRegex(@"dissented by PID (\d+) \((.*)\)", RegexOptions.IgnoreCase)]
    private static partial Regex Dissenter();
}
