using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class VolumeMonitorTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly VolumeInfo Usb = new("USB", "/Volumes/USB");
    private static readonly VolumeInfo Backup = new("Backup", "/Volumes/Backup");

    private static VolumeMonitor Monitor(Func<IReadOnlyList<VolumeInfo>> reader) => new(reader, TimeSpan.FromHours(1));

    [Fact]
    public void RaisesOneEventPerActualChangeAfterPublishingTheSnapshot()
    {
        IReadOnlyList<VolumeInfo> mounted = Array.Empty<VolumeInfo>();
        using var monitor = Monitor(() => mounted);
        var published = new List<IReadOnlyList<VolumeInfo>>();
        monitor.Changed += (sender, _) => published.Add(((IVolumeMonitor)sender!).Volumes);

        monitor.Poll();
        Assert.Empty(published);
        var renamed = new VolumeInfo("Work", "/Volumes/Work");
        foreach (var next in new VolumeInfo[][] { new[] { Usb }, new[] { Backup, Usb }, new[] { Backup, renamed }, new[] { Backup } })
        {
            var before = published.Count;
            mounted = next;
            monitor.Poll();
            mounted = (VolumeInfo[])next.Clone();
            monitor.Poll();
            Assert.Equal(before + 1, published.Count);
            Assert.Equal(next, published[^1]);
        }
    }

    [Fact]
    public void FreeSpaceChangeRaisesTheEvent()
    {
        IReadOnlyList<VolumeInfo> mounted = new[] { Usb with { FreeBytes = 1 } };
        using var monitor = Monitor(() => mounted);
        monitor.Poll();
        var events = 0;
        monitor.Changed += (_, _) => events++;

        monitor.Poll();
        Assert.Equal(0, events);
        mounted = new[] { Usb with { FreeBytes = 2 } };
        monitor.Poll();

        Assert.Equal(1, events);
        Assert.Equal(2, monitor.Volumes[0].FreeBytes);
    }

    [Fact]
    public async Task RefreshReadsAgainWithoutOverlappingARunningPoll()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var active = 0;
        var overlapped = false;
        using var monitor = Monitor(() =>
        {
            overlapped |= Interlocked.Increment(ref active) > 1;
            var read = ++reads;
            if (read == 1)
            {
                entered.TrySetResult();
                release.Wait(Timeout);
            }
            Interlocked.Decrement(ref active);
            return read == 1 ? new[] { Usb } : new[] { Backup };
        });

        var first = monitor.RefreshAsync();
        await entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        var second = monitor.RefreshAsync();
        Assert.False(second.IsCompleted);
        release.Set();
        await Task.WhenAll(first, second).WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(2, reads);
        Assert.False(overlapped);
        Assert.Equal(new[] { Backup }, monitor.Volumes);
    }

    [Fact]
    public void ReadFailureKeepsSnapshotAndRecovers()
    {
        Func<IReadOnlyList<VolumeInfo>> read = () => new[] { Usb };
        using var monitor = Monitor(() => read());
        monitor.Poll();
        var events = 0;
        monitor.Changed += (_, _) => events++;

        read = () => throw new IOException("mount table unavailable");
        monitor.Poll();
        monitor.Poll();
        Assert.Equal(new[] { Usb }, monitor.Volumes);
        Assert.Equal(0, events);

        read = () => new[] { Backup, Usb };
        monitor.Poll();
        Assert.Equal(new[] { Backup, Usb }, monitor.Volumes);
        Assert.Equal(1, events);
    }

    [Fact]
    public void ThrowingSubscriberDoesNotAffectOthersOrLaterPolls()
    {
        IReadOnlyList<VolumeInfo> mounted = new[] { Usb };
        using var monitor = Monitor(() => mounted);
        var events = 0;
        monitor.Changed += (_, _) => throw new InvalidOperationException("observer");
        monitor.Changed += (_, _) => events++;

        monitor.Poll();
        mounted = Array.Empty<VolumeInfo>();
        monitor.Poll();

        Assert.Equal(2, events);
    }

    [Fact]
    public async Task StartReadsInTheBackgroundAndNeverOverlapsABlockedRead()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = 0;
        var overlapped = false;
        using var monitor = new VolumeMonitor(() =>
        {
            overlapped |= Interlocked.Increment(ref active) > 1;
            entered.TrySetResult();
            release.Wait(Timeout);
            Interlocked.Decrement(ref active);
            return new[] { Usb };
        }, TimeSpan.FromMilliseconds(1));
        monitor.Changed += (_, _) => changed.TrySetResult();

        monitor.Start();
        monitor.Start();
        await entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        Assert.Empty(monitor.Volumes);
        await Task.Delay(20, TestContext.Current.CancellationToken);
        release.Set();
        await changed.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { Usb }, monitor.Volumes);
        Assert.False(overlapped);
    }

    [Fact]
    public void StartedMonitorPollsRepeatedly()
    {
        using var polls = new CountdownEvent(3);
        using var monitor = new VolumeMonitor(() =>
        {
            if (!polls.IsSet) polls.Signal();
            return Array.Empty<VolumeInfo>();
        }, TimeSpan.FromMilliseconds(1));

        monitor.Start();

        Assert.True(polls.Wait(Timeout, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DisposeStopsReadsAndEventsEvenDuringAPoll()
    {
        var reads = 0;
        var events = 0;
        VolumeMonitor monitor = null!;
        monitor = Monitor(() => { reads++; monitor.Dispose(); return new[] { Usb }; });
        monitor.Changed += (_, _) => events++;

        monitor.Poll();
        monitor.Poll();
        monitor.Dispose();

        Assert.Equal(1, reads);
        Assert.Equal(0, events);
        Assert.Empty(monitor.Volumes);
    }
}
