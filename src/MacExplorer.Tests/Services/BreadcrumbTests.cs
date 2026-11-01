using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Services;

public class BreadcrumbTests
{
    [AvaloniaFact]
    public async Task BrowserNavigationBuildsBreadcrumbTargetsAndBreadcrumbCommandNavigates()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var target = f.Folder("parent/child");
        await left.NavigateToAsync(target);
        Assert.Equal(Path.GetPathRoot(target), vm.Breadcrumbs.First().Path);
        Assert.False(vm.Breadcrumbs.First().ShowSeparator);
        Assert.All(vm.Breadcrumbs.Skip(1), item => Assert.True(item.ShowSeparator));
        Assert.Equal(target, vm.Breadcrumbs.Last().Path);
        Assert.Equal("child", vm.Breadcrumbs.Last().Name);
        Assert.Equal(target, vm.AddressText);
        var parent = vm.Breadcrumbs[vm.Breadcrumbs.Count - 2];
        await vm.NavigateBreadcrumbCommand.ExecuteAsync(parent);
        Assert.Equal(Path.GetDirectoryName(target), left.CurrentPath);
        Assert.Equal(left.CurrentPath, vm.AddressText);
    }
}
