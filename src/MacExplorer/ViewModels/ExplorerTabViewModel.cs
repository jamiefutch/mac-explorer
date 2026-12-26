using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MacExplorer.ViewModels;

public sealed class ExplorerTabViewModel : ObservableObject
{
    private bool _isActive;
    private string _title = "New tab";
    private bool _isRightActive;

    public FileBrowserViewModel LeftBrowser { get; }
    public FileBrowserViewModel RightBrowser { get; }
    public FileBrowserViewModel ActiveBrowser => _isRightActive ? RightBrowser : LeftBrowser;
    public bool IsLeftActive => !_isRightActive;
    public bool IsRightActive => _isRightActive;
    public bool IsActive { get => _isActive; internal set => SetProperty(ref _isActive, value); }
    public bool HasRunningOperation => LeftBrowser.HasRunningOperation || RightBrowser.HasRunningOperation;
    public string Title { get => _title; private set => SetProperty(ref _title, value); }

    public ExplorerTabViewModel(FileBrowserViewModel leftBrowser, FileBrowserViewModel rightBrowser)
    {
        LeftBrowser = leftBrowser ?? throw new ArgumentNullException(nameof(leftBrowser));
        RightBrowser = rightBrowser ?? throw new ArgumentNullException(nameof(rightBrowser));
        LeftBrowser.PropertyChanged += OnBrowserChanged;
        RightBrowser.PropertyChanged += OnBrowserChanged;
        UpdateTitle();
    }

    public bool ActivateBrowser(FileBrowserViewModel browser)
    {
        if (browser == LeftBrowser)
        {
            if (!_isRightActive) return false;
            _isRightActive = false;
        }
        else if (browser == RightBrowser)
        {
            if (_isRightActive) return false;
            _isRightActive = true;
        }
        else return false;

        OnPropertyChanged(nameof(ActiveBrowser));
        OnPropertyChanged(nameof(IsLeftActive));
        OnPropertyChanged(nameof(IsRightActive));
        UpdateTitle();
        return true;
    }

    public async Task<bool> StopOperationsAsync() =>
        (await Task.WhenAll(LeftBrowser.StopOperationAsync(), RightBrowser.StopOperationAsync())).All(succeeded => succeeded);

    private void OnBrowserChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileBrowserViewModel.CurrentPath)
            && sender == ActiveBrowser)
            UpdateTitle();
    }

    private void UpdateTitle()
    {
        var path = ActiveBrowser.CurrentPath;
        var name = string.IsNullOrWhiteSpace(path)
            ? "New tab"
            : ActiveBrowser.IsTrash ? "Trash"
            : Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        Title = string.IsNullOrWhiteSpace(name) ? path : name;
    }
}
