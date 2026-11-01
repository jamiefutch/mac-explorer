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
        Assert.Equal("/home", history.GoBack());
        Assert.True(history.CanGoForward);
        Assert.Equal("/home/docs", history.GoForward());
    }
}
