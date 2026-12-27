using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class DriveEjectorTests
{
    private const string Diskutil = "/usr/sbin/diskutil";
    private static readonly VolumeInfo Usb = new("USB", "/Volumes/USB", null, DriveEjection.DiskutilEject, "disk4");
    private static readonly VolumeInfo Linux = new("USB", "/media/me/USB", null, DriveEjection.Umount);

    private sealed class FakeRunner(params ArchiveProcessResult[] results) : IArchiveProcessRunner
    {
        private readonly Queue<ArchiveProcessResult> _results = new(results);
        public List<string[]> Calls { get; } = new();
        public Func<CancellationToken, Task>? Before { get; init; }

        public async Task<ArchiveProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
            IProgress<string>? output, CancellationToken cancellationToken, string? input = null)
        {
            Calls.Add(arguments.Prepend(executable).ToArray());
            if (Before is not null) await Before(cancellationToken);
            return _results.Dequeue();
        }
    }

    private static ArchiveProcessResult Ok(string output = "") => new(0, output, "");
    private static ArchiveProcessResult Info(bool isInternal, bool removable) => Ok($"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Content</key><string>Internal</string>
          <key>Internal</key>{(isInternal ? "<true/>" : "<false/>")}
          <key>RemovableMediaOrExternalDevice</key>{(removable ? "<true/>" : "<false/>")}
        </dict>
        </plist>
        """);

    private static async Task<EjectResult> EjectAsync(FakeRunner runner, VolumeInfo volume, FakeVolumeMonitor? monitor = null)
    {
        var ejector = new DriveEjector(monitor ?? new FakeVolumeMonitor(), runner);
        var events = new List<string>();
        ejector.Ejecting += (_, _) => events.Add("ejecting");
        ejector.Finished += (_, args) => events.Add($"finished {args.Succeeded}");
        var result = await ejector.EjectAsync(volume);
        Assert.Equal(new[] { "ejecting", $"finished {result.Outcome == EjectOutcome.Succeeded}" }, events);
        Assert.False(ejector.IsEjecting(volume.Path));
        return result;
    }

    [Theory]
    [InlineData("/Volumes/USB")]
    [InlineData("/Volumes/My \"best\" drive's 写真 $(x)")]
    public async Task EachMechanismPassesThePathAsOneArgument(string path)
    {
        var runner = new FakeRunner(Info(false, true), Ok());
        Assert.Equal(new EjectResult(EjectOutcome.Succeeded), await EjectAsync(runner, Usb with { Path = path }));
        Assert.Equal(new[] { new[] { Diskutil, "info", "-plist", path }, new[] { Diskutil, "eject", path } }, runner.Calls);

        runner = new FakeRunner(Ok());
        await EjectAsync(runner, Usb with { Path = path, Ejection = DriveEjection.DiskutilUnmount });
        Assert.Equal(new[] { Diskutil, "unmount", path }, Assert.Single(runner.Calls));

        runner = new FakeRunner(Ok());
        await EjectAsync(runner, Usb with { Path = path, Ejection = DriveEjection.Umount });
        Assert.Equal(new[] { "/usr/bin/env", "LC_ALL=C", "umount", path }, Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData(true, false, EjectOutcome.NotRemovable)]
    [InlineData(true, true, EjectOutcome.Succeeded)]
    [InlineData(false, false, EjectOutcome.Succeeded)]
    public async Task InternalDrivesAreRefusedWithoutAnEjectCall(bool isInternal, bool removable, EjectOutcome expected)
    {
        var runner = new FakeRunner(Info(isInternal, removable), Ok());

        Assert.Equal(expected, (await EjectAsync(runner, Usb)).Outcome);
        Assert.Equal(expected == EjectOutcome.Succeeded ? 2 : 1, runner.Calls.Count);
    }

    [Theory]
    [InlineData(1, "Could not find disk: /Volumes/USB")]
    [InlineData(0, "not a property list")]
    [InlineData(0, "")]
    [InlineData(0, "<plist></plist>")]
    public async Task UnusableDriveInformationFailsWithoutAnEjectCall(int exitCode, string output)
    {
        var runner = new FakeRunner(new ArchiveProcessResult(exitCode, output, ""));

        var result = await EjectAsync(runner, Usb);

        Assert.Equal(EjectOutcome.Failed, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));
        Assert.Single(runner.Calls);
    }

    [Theory]
    [InlineData("Unmount was dissented by PID 812 (/System/Applications/TextEdit.app/Contents/MacOS/TextEdit)\nDissenter parent PPID 1 (/sbin/launchd)", "TextEdit")]
    [InlineData("Volume USB on disk4s1 failed to unmount: dissented by PID 9 (/Applications/My App (beta))", "My App (beta)")]
    [InlineData("Unmount was dissented by PID 0 (kernel)", null)]
    [InlineData("Unmount was dissented by the system", null)]
    [InlineData("Unmount of all volumes on disk4 failed: at least one volume could not be unmounted", null)]
    [InlineData("umount: /media/me/USB: target is busy.", null)]
    public async Task ADriveInUseNamesTheBlockingAppIfKnown(string message, string? app)
    {
        foreach (var result in new ArchiveProcessResult[] { new(1, message, ""), new(32, "", message) })
            Assert.Equal(new EjectResult(EjectOutcome.InUse, app), await EjectAsync(new FakeRunner(result), Linux));
    }

    [Fact]
    public async Task OwnProcessIsNamedAsMacExplorer() =>
        Assert.Equal(new EjectResult(EjectOutcome.InUse, "Mac Explorer"), await EjectAsync(new FakeRunner(
            new ArchiveProcessResult(1, $"Unmount was dissented by PID {Environment.ProcessId} (/usr/bin/dotnet)", "")), Linux));

    [Theory]
    [InlineData("Started\n", "\numount: must be superuser to unmount.\n\n", "umount: must be superuser to unmount.")]
    [InlineData("Disk failed to eject\n", "", "Disk failed to eject")]
    [InlineData("", "", "exit code 3")]
    public async Task OtherFailuresReportTheLastOutputLine(string output, string error, string detail) =>
        Assert.Equal(new EjectResult(EjectOutcome.Failed, detail),
            await EjectAsync(new FakeRunner(new ArchiveProcessResult(3, output, error)), Linux));

    [Fact]
    public async Task AToolThatCannotStartIsAFailure() =>
        Assert.Equal(new EjectResult(EjectOutcome.Failed, "no such file"), await EjectAsync(
            new FakeRunner { Before = _ => throw new Win32Exception(2, "no such file") }, Linux));

    [Fact]
    public async Task AHangingToolTimesOut()
    {
        var finished = 0;
        var ejector = new DriveEjector(new FakeVolumeMonitor(),
            new FakeRunner { Before = token => Task.Delay(Timeout.Infinite, token) }, TimeSpan.FromMilliseconds(20));
        ejector.Finished += (_, args) => finished += args.Succeeded ? 100 : 1;

        Assert.Equal(new EjectResult(EjectOutcome.TimedOut), await ejector.EjectAsync(Linux));
        Assert.Equal(1, finished);
    }

    [Fact]
    public async Task EjectingIncludesEveryVolumeOnTheDiskAndRejectsASecondCall()
    {
        var sibling = Usb with { Name = "DATA", Path = "/Volumes/DATA" };
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(sibling, Usb with { Name = "Other", Path = "/Volumes/Other", Disk = "disk5" }, Usb, Linux);
        var gate = new TaskCompletionSource();
        var runner = new FakeRunner(Info(false, true), Ok()) { Before = _ => gate.Task };
        var ejector = new DriveEjector(monitor, runner);
        var log = new List<string>();
        ejector.Ejecting += (_, args) => log.Add("ejecting " + string.Join(",", args.Volumes.Select(volume => volume.Name)));
        ejector.Finished += (_, args) => log.Add("finished " + string.Join(",", args.Volumes.Select(volume => volume.Name)));
        monitor.Refreshing = () => log.Add("refresh");

        var first = ejector.EjectAsync(Usb);
        Assert.True(ejector.IsEjecting(Usb.Path));
        Assert.True(ejector.IsEjecting(sibling.Path));
        Assert.False(ejector.IsEjecting("/Volumes/Other"));
        Assert.Equal(EjectOutcome.AlreadyEjecting, (await ejector.EjectAsync(Usb)).Outcome);
        Assert.Equal(EjectOutcome.AlreadyEjecting, (await ejector.EjectAsync(sibling)).Outcome);
        gate.SetResult();

        Assert.Equal(EjectOutcome.Succeeded, (await first).Outcome);
        Assert.Equal(new[] { "ejecting USB,DATA", "refresh", "finished USB,DATA" }, log);
        Assert.False(ejector.IsEjecting(sibling.Path));
    }

    [Fact]
    public async Task ABusyWindowPreventsTheEjectionButOthersAreStillTold()
    {
        var runner = new FakeRunner();
        var ejector = new DriveEjector(new FakeVolumeMonitor(), runner);
        var finished = 0;
        ejector.Ejecting += (_, args) => args.IsBusy = true;
        ejector.Finished += (_, args) => finished += args.Succeeded ? 100 : 1;

        Assert.Equal(EjectOutcome.BusyHere, (await ejector.EjectAsync(Usb)).Outcome);
        Assert.Empty(runner.Calls);
        Assert.Equal(1, finished);
    }

    [Fact]
    public async Task FailingObserversAndRefreshDoNotLeaveTheDriveStuck()
    {
        var ejector = new DriveEjector(new FakeVolumeMonitor { Refreshing = () => throw new InvalidOperationException("refresh") },
            new FakeRunner(Ok(), Ok()));
        var finished = 0;
        ejector.Ejecting += (_, _) => throw new InvalidOperationException("observer");
        ejector.Finished += (_, _) => throw new InvalidOperationException("observer");
        ejector.Finished += (_, _) => finished++;

        for (var i = 1; i <= 2; i++)
        {
            Assert.Equal(EjectOutcome.Succeeded, (await ejector.EjectAsync(Linux)).Outcome);
            Assert.Equal(i, finished);
        }
    }

    [Fact]
    public async Task VolumesWithoutAMechanismAreNotRemovable()
    {
        var runner = new FakeRunner();
        Assert.Equal(EjectOutcome.NotRemovable, (await new DriveEjector(new FakeVolumeMonitor(), runner)
            .EjectAsync(Usb with { Ejection = DriveEjection.None })).Outcome);
        Assert.Empty(runner.Calls);
    }
}
