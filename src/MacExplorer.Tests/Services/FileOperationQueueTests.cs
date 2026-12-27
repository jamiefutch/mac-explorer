using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Services;

public class FileOperationQueueTests
{
    private readonly FileOperationQueue _queue;
    private readonly List<string> _log = [];

    public FileOperationQueueTests()
    {
        var volumes = new Mock<IVolumeLocator>();
        volumes.Setup(x => x.VolumeOf(It.IsAny<string>())).Returns((string path) => "/" + path.Split('/')[1]);
        _queue = new FileOperationQueue(volumes.Object);
    }

    private static FileOperation Copy(params string[] paths) =>
        new(paths, isCopy: true) { DrivePaths = paths, MayWait = true, Activity = new() { Title = paths[0], IsActive = true, CanCancel = true } };

    private (TaskCompletionSource Release, Task Done) Start(FileOperation operation, string name)
    {
        var release = new TaskCompletionSource();
        var done = _queue.RunAsync(operation, () => { _log.Add(name); return release.Task; }, () => Task.CompletedTask);
        return (release, done);
    }

    private static async Task<bool> Eventually(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(5);
        return condition();
    }

    [Fact]
    public async Task OneTransferRunsPerDriveAndOthersFollowInOrder()
    {
        var first = Start(Copy("/a/1", "/b/1"), "first");
        var sameDrive = Copy("/b/2", "/c/2");
        var second = Start(sameDrive, "second");
        var third = Start(Copy("/c/3"), "third");
        var free = Start(Copy("/d/4"), "free");
        Assert.Equal(["first", "free"], _log);
        Assert.Equal("Waiting", sameDrive.Activity!.Status);
        Assert.Contains("/a/1", sameDrive.Activity.Details);

        first.Release.SetResult();
        Assert.True(await Eventually(() => _log.Count == 3));
        Assert.Equal("second", _log[2]);
        Assert.Equal("Starting", sameDrive.Activity.Status);
        second.Release.SetResult();
        Assert.True(await Eventually(() => _log.Count == 4));
        third.Release.SetResult();
        free.Release.SetResult();
        await Task.WhenAll(first.Done, second.Done, third.Done, free.Done);
        Assert.False(_queue.HasActive);
    }

    [Theory]
    [InlineData("/a/folder/item", true)]
    [InlineData("/a", true)]
    [InlineData("/a/folder", true)]
    [InlineData("/a/folder2", false)]
    public async Task AQuickChangeToTheSameItemsIsRefused(string path, bool refused)
    {
        var (release, done) = Start(Copy("/a/folder"), "copy");
        var quick = _queue.RunAsync(new FileOperation([path]), () => { _log.Add("quick"); return Task.CompletedTask; }, () => Task.CompletedTask);
        if (refused) Assert.Contains("“/a/folder” is still using these items", (await Assert.ThrowsAsync<InvalidOperationException>(() => quick)).Message);
        else await quick;
        Assert.Equal(!refused, _log.Contains("quick"));
        Assert.Equal(path != "/a/folder2", _queue.IsOperatingOn(path));
        release.SetResult();
        await done;
        Assert.False(_queue.IsOperatingOn(path));
    }

    [Fact]
    public async Task AnOperationWithUnknownPathsTouchesEverything()
    {
        var (release, done) = Start(Copy("/a/1"), "copy");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _queue.RunAsync(new FileOperation([]), () => Task.CompletedTask, () => Task.CompletedTask));
        release.SetResult();
        await done;
    }

    [Fact]
    public async Task CancellingAWaitingOperationNeverStartsItAndLetsTheNextOneRun()
    {
        var first = Start(Copy("/a/1"), "first");
        var waiting = Copy("/a/2", "/b/2");
        var second = Start(waiting, "second");
        var third = Start(Copy("/b/3"), "third");
        waiting.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.Done);
        Assert.True(await Eventually(() => _log.Count == 2));
        Assert.Equal(["first", "third"], _log);
        Assert.False(waiting.HasFailed);
        first.Release.SetResult();
        third.Release.SetResult();
        await Task.WhenAll(first.Done, third.Done);
    }

    [Fact]
    public async Task StopAllCancelsEverythingAndWaitsForTheCurrentStep()
    {
        var running = Copy("/a/1");
        var first = Start(running, "first");
        var second = Start(Copy("/a/2"), "second");
        var stopping = _queue.StopAllAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.Done);
        Assert.True(running.CancellationToken.IsCancellationRequested);
        Assert.Equal("Cancelling", running.Activity!.Status);
        Assert.False(stopping.IsCompleted);
        first.Release.SetResult();
        Assert.True(await stopping);
        Assert.Equal(["first"], _log);
    }

    [Fact]
    public async Task AFailureIsReportedAndDoesNotHoldUpTheNextOperation()
    {
        var first = Start(Copy("/a/1"), "first");
        var second = Start(Copy("/a/2"), "second");
        var stopping = _queue.HasActive;
        first.Release.SetException(new IOException("disk gone"));
        await Assert.ThrowsAsync<IOException>(() => first.Done);
        Assert.True(await Eventually(() => _log.Count == 2));
        second.Release.SetResult();
        await second.Done;
        Assert.True(stopping);
    }

    [Fact]
    public void OnlyFinishedOperationsLeaveTheHistory()
    {
        var active = new FileOperationActivityViewModel { IsActive = true };
        _queue.Show(active);
        for (var i = 0; i < 15; i++) _queue.Show(new FileOperationActivityViewModel());
        Assert.Equal(10, _queue.History.Count);
        Assert.Contains(active, _queue.History);
    }
}
