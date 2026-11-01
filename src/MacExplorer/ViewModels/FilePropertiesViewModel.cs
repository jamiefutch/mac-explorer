using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>
/// View model for file properties dialog
/// </summary>
public partial class FilePropertiesViewModel : ViewModelBase
{
    private readonly IFileSystemService _fileSystemService;

    [ObservableProperty]
    private string _fileName = string.Empty;

    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    private string _fileSize = string.Empty;

    [ObservableProperty]
    private string _fileType = string.Empty;

    [ObservableProperty]
    private DateTime _dateCreated;

    [ObservableProperty]
    private DateTime _dateModified;

    [ObservableProperty]
    private DateTime _dateAccessed;

    [ObservableProperty]
    private bool _isReadOnly;

    [ObservableProperty]
    private bool _isHidden;

    [ObservableProperty]
    private bool _isSystem;

    [ObservableProperty]
    private ObservableCollection<string> _permissions = new ObservableCollection<string>();

    public FilePropertiesViewModel(IFileSystemService fileSystemService)
    {
        _fileSystemService = fileSystemService;
    }

    [RelayCommand]
    private async Task LoadPropertiesAsync(string filePath)
    {
        if (string.IsNullOrEmpty(filePath))
            return;

        try
        {
            var fileSystemObject = await _fileSystemService.GetFileSystemObjectAsync(filePath);

            FileName = fileSystemObject switch
            {
                FileItem f => f.Name,
                DirectoryItem d => d.Name,
                _ => Path.GetFileName(filePath)
            };

            FilePath = filePath;

            var size = fileSystemObject switch
            {
                FileItem f => f.Size,
                DirectoryItem d => d.Size,
                _ => 0
            };

            FileSize = GetFormattedSize(size);
            FileType = fileSystemObject switch
            {
                FileItem f => f.Type,
                DirectoryItem d => d.Type,
                _ => "Unknown"
            };

            DateCreated = fileSystemObject switch
            {
                FileItem f => f.DateCreated,
                DirectoryItem d => d.DateCreated,
                _ => DateTime.Now
            };

            DateModified = fileSystemObject switch
            {
                FileItem f => f.DateModified,
                DirectoryItem d => d.DateModified,
                _ => DateTime.Now
            };

            DateAccessed = fileSystemObject switch
            {
                FileItem f => f.DateAccessed,
                DirectoryItem d => d.DateAccessed,
                _ => DateTime.Now
            };

            IsReadOnly = fileSystemObject switch
            {
                FileItem f => f.IsReadOnly,
                DirectoryItem d => d.IsReadOnly,
                _ => false
            };

            IsHidden = fileSystemObject switch
            {
                FileItem f => f.IsHidden,
                DirectoryItem d => d.IsHidden,
                _ => false
            };

            IsSystem = fileSystemObject switch
            {
                FileItem f => f.IsSystem,
                DirectoryItem d => d.IsSystem,
                _ => false
            };
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load properties: {ex.Message}");
        }
    }

    private string GetFormattedSize(long size)
    {
        if (size < 1024)
            return $"{size} B";
        if (size < 1024 * 1024)
            return $"{size / 1024.0:F1} KB";
        if (size < 1024 * 1024 * 1024)
            return $"{size / (1024.0 * 1024.0):F1} MB";
        return $"{size / (1024.0 * 1024.0 * 1024.0):F1} GB";
    }

    [RelayCommand]
    private void Close()
    {
        // Close the dialog
    }
}
