using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class FreeSpaceReaderTests
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(10);
    private static readonly VolumeInfo Usb = new("USB", "/Volumes/USB", Ejection: DriveEjection.DiskutilEject);
    private static readonly VolumeInfo Backup = new("Backup", "/Volumes/Backup");

    [Fact]
    public void FillsUnknownValuesOnEveryCallAndLeavesFailuresUnknown()
    {
        long free = 10;
        var reader = new FreeSpaceReader(path => path == Usb.Path ? free++ : throw new IOException("gone"), Generous);

        Assert.Equal(new[] { Backup, Usb with { FreeBytes = 10 } }, reader.Fill(new[] { Backup, Usb }));
        Assert.Equal(new[] { Usb with { FreeBytes = 11 } }, reader.Fill(new[] { Usb }));
    }

    [Fact]
    public void NeverProbesNetworkSharesOrKnownValues()
    {
        var probed = false;
        var reader = new FreeSpaceReader(_ => { probed = true; return 1; }, Generous);
        var volumes = new[] { new VolumeInfo("Share", "/Volumes/Share", null, DriveEjection.DiskutilUnmount), Usb with { FreeBytes = 5 } };

        Assert.Equal(volumes, reader.Fill(volumes));
        Assert.False(probed);
    }

    [Fact]
    public async Task ABlockedProbeIsNotRepeatedAndKeepsTheLastValue()
    {
        using var release = new ManualResetEventSlim();
        var calls = 0;
        var blocked = false;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // The first probe has all the time it needs; the second one never returns within the budget.
        var reader = new FreeSpaceReader(_ =>
        {
            Interlocked.Increment(ref calls);
            if (!Volatile.Read(ref blocked)) return 10;
            release.Wait(Generous);
            finished.TrySetResult();
            return 20;
        }, TimeSpan.FromSeconds(1));
        Assert.Equal(10, reader.Fill(new[] { Usb })[0].FreeBytes);

        Volatile.Write(ref blocked, true);
        Assert.Equal(10, reader.Fill(new[] { Usb })[0].FreeBytes);
        Assert.Equal(10, reader.Fill(new[] { Usb })[0].FreeBytes);
        Assert.Equal(2, calls);

        // A different drive mounted at the same path must not inherit the old value.
        Assert.Empty(reader.Fill(Array.Empty<VolumeInfo>()));
        Assert.Null(reader.Fill(new[] { Usb })[0].FreeBytes);
        Assert.Equal(2, calls);

        Volatile.Write(ref blocked, false);
        release.Set();
        await finished.Task.WaitAsync(Generous, TestContext.Current.CancellationToken);
        Assert.NotNull(reader.Fill(new[] { Usb })[0].FreeBytes);
    }
}
