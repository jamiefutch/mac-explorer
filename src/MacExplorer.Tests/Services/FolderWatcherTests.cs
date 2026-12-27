using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class FolderWatcherTests
{
    [Fact]
    public async Task ABurstOfChangesIsReportedOnceAndNothingAfterStopping()
    {
        using var temp = new TemporaryDirectory();
        var token = TestContext.Current.CancellationToken;
        var reports = 0;
        var reported = new SemaphoreSlim(0);
        using var watcher = new FolderWatcher(() => { Interlocked.Increment(ref reports); reported.Release(); });
        watcher.Watch(temp.Path);
        Assert.True(watcher.IsWatching);
        await Task.Delay(300, token);
        for (var i = 0; i < 20; i++) temp.File($"{i}.txt");
        Assert.True(await reported.WaitAsync(TimeSpan.FromSeconds(10), token));
        await Task.Delay(1000, token);
        Assert.InRange(reports, 1, 3);

        watcher.Stop();
        Assert.False(watcher.IsWatching);
        var before = reports;
        temp.File("late.txt");
        await Task.Delay(800, token);
        Assert.Equal(before, reports);
    }

    [Fact]
    public void AMissingFolderIsNotWatchedAndADisposedWatcherStaysOff()
    {
        using var temp = new TemporaryDirectory();
        var watcher = new FolderWatcher(() => { });
        watcher.Watch(Path.Combine(temp.Path, "missing"));
        Assert.False(watcher.IsWatching);
        watcher.Watch(temp.Path);
        Assert.True(watcher.IsWatching);
        watcher.Dispose();
        watcher.Watch(temp.Path);
        Assert.False(watcher.IsWatching);
    }
}
