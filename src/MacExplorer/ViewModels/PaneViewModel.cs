using CommunityToolkit.Mvvm.ComponentModel;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

public partial class PaneViewModel : ObservableObject
{
    private readonly FileBrowserViewModel _browser;

    public PaneViewModel(FileBrowserViewModel browser, string initialPath)
    {
        _browser = browser;
        _ = _browser.NavigateToAsync(initialPath);
    }

    public FileBrowserViewModel Browser => _browser;
}
