using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class NavigationHistoryServiceTests
{
    [Fact]
    public void NavigateBackAndForward_TracksLocations()
    {
        var history = new NavigationHistoryService();
        history.NavigateTo("/home");
        history.NavigateTo("/home/docs");
        Assert.True(history.CanGoBack);
        Assert.Equal("/home", history.GoBack()!.Path);
        Assert.True(history.CanGoForward);
        Assert.Equal("/home/docs", history.GoForward()!.Path);
    }

    [Fact]
    public void SelectionSnapshotsAreCapturedPerEntryAndRestoredSymmetrically()
    {
        var history = new NavigationHistoryService();
        history.NavigateTo("/home");
        // The browser records the outgoing folder's selection just before navigating.
        history.RecordSelection(new[] { "/home/a.txt", "/home/b.txt" });
        history.NavigateTo("/home/docs");
        history.RecordSelection(new[] { "/home/docs/c.txt" });

        var back = history.GoBack()!;
        Assert.Equal("/home", back.Path);
        Assert.Equal(new[] { "/home/a.txt", "/home/b.txt" }, back.SelectedPaths);

        // Going back carried the snapshot of /home/docs onto the forward stack.
        var forward = history.GoForward()!;
        Assert.Equal("/home/docs", forward.Path);
        Assert.Equal(new[] { "/home/docs/c.txt" }, forward.SelectedPaths);
    }

    [Fact]
    public void RecordSelectionWithoutACurrentEntryIsANoOp()
    {
        var history = new NavigationHistoryService();
        history.RecordSelection(new[] { "/x" });
        Assert.Null(history.Current);
        Assert.False(history.CanGoBack);
    }

    [Fact]
    public void FreshNavigationClearsForwardStackButKeepsRecordedSelection()
    {
        var history = new NavigationHistoryService();
        history.NavigateTo("/a");
        history.RecordSelection(new[] { "/a/one.txt" });
        history.NavigateTo("/b");
        history.GoBack();
        Assert.True(history.CanGoForward);

        history.NavigateTo("/c");

        Assert.False(history.CanGoForward);
        var back = history.GoBack()!;
        Assert.Equal("/a", back.Path);
        Assert.Equal(new[] { "/a/one.txt" }, back.SelectedPaths);
    }

    [Fact]
    public void NavigateToSamePathKeepsTheCurrentEntryAndItsSelection()
    {
        var history = new NavigationHistoryService();
        history.NavigateTo("/a");
        history.RecordSelection(new[] { "/a/one.txt" });
        history.NavigateTo("/a");
        Assert.False(history.CanGoBack);
        Assert.Equal(new[] { "/a/one.txt" }, history.Current!.SelectedPaths);
    }
}
