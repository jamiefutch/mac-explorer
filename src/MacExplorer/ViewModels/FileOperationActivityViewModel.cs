using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Input;

namespace MacExplorer.ViewModels;

public partial class FileOperationActivityViewModel : ObservableObject
{
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private string _details = string.Empty;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isIndeterminate;
    [ObservableProperty] private bool _canCancel;
    [ObservableProperty] private bool _canDismiss;

    public ICommand? CancelCommand { get; internal set; }
    public ICommand? DismissCommand { get; internal set; }
}
