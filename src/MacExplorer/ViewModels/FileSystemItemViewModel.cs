using CommunityToolkit.Mvvm.ComponentModel;
using MacExplorer.Models;

namespace MacExplorer.ViewModels;

public partial class FileSystemItemViewModel : ObservableObject
{
    [ObservableProperty]
    private FileSystemObject _model;

    [ObservableProperty]
    private bool _isSelected;

    public FileSystemItemViewModel(FileSystemObject model)
    {
        _model = model;
    }

    public string Name => Model.Name;
    public string Path => Model.Path;
    public long Size => Model.Size;
    public string Type => Model.Type;
    public string Icon => Model.Icon;
    public bool IsFolder => Model.IsFolder;
    public bool IsFile => Model.IsFile;
}
