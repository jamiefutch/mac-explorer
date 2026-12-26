namespace MacExplorer.ViewModels;

public class BreadcrumbItem
{
    public BreadcrumbItem() { }
    public BreadcrumbItem(string name, string path) { Name = name; Path = path; }

    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public System.Windows.Input.ICommand? NavigateCommand { get; set; }
    public bool ShowSeparator { get; set; } = true;
}
