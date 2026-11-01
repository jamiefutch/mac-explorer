using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.ObjectModel;

namespace MacExplorer.ViewModels;

public partial class AddressBarViewModel : ObservableObject
{
    [ObservableProperty]
    private string _path = string.Empty;

    [ObservableProperty]
    private ObservableCollection<BreadcrumbItem> _breadcrumbs = new();

    public AddressBarViewModel()
    {
        UpdateBreadcrumbs();
    }

    partial void OnPathChanged(string value)
    {
        UpdateBreadcrumbs();
    }

    private void UpdateBreadcrumbs()
    {
        Breadcrumbs.Clear();
        if (string.IsNullOrEmpty(Path)) return;
        var parts = Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = "";
        foreach (var part in parts)
        {
            current += "/" + part;
            var destination = current;
            Breadcrumbs.Add(new BreadcrumbItem
            {
                Name = part,
                Path = current,
                NavigateCommand = new RelayCommand(() => Path = destination)
            });
        }
    }
}

public class BreadcrumbItem
{
    public BreadcrumbItem() { }
    public BreadcrumbItem(string name, string path) { Name = name; Path = path; }

    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public System.Windows.Input.ICommand? NavigateCommand { get; set; }
    public bool ShowSeparator { get; set; } = true;
}
