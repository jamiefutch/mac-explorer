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
/// View model for the preview pane
/// </summary>
public partial class PreviewViewModel : ViewModelBase
{
    private readonly IPreviewService _previewService;

    [ObservableProperty]
    private string _previewContent = string.Empty;

    [ObservableProperty]
    private string _currentFilePath = string.Empty;

    [ObservableProperty]
    private bool _canPreview;

    [ObservableProperty]
    private PreviewType _previewType;

    public PreviewViewModel(IPreviewService previewService)
    {
        _previewService = previewService;
    }

    [RelayCommand]
    private async Task LoadPreviewAsync(string filePath)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            PreviewContent = string.Empty;
            CurrentFilePath = string.Empty;
            CanPreview = false;
            return;
        }

        try
        {
            CurrentFilePath = filePath;
            CanPreview = await _previewService.CanPreviewAsync(filePath);

            if (CanPreview)
            {
                PreviewContent = await _previewService.GetPreviewHtmlAsync(filePath);
                PreviewType = _previewService.GetPreviewType(filePath);
            }
            else
            {
                PreviewContent = GetNotPreviewableContent(filePath);
            }
        }
        catch (Exception ex)
        {
            PreviewContent = GetErrorContent($"Failed to load preview: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ClosePreviewAsync()
    {
        await _previewService.ClosePreviewAsync();
        PreviewContent = string.Empty;
        CurrentFilePath = string.Empty;
    }

    private string GetNotPreviewableContent(string filePath)
    {
        return $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; padding: 40px; text-align: center; color: #666; }}
        .icon {{ font-size: 64px; margin-bottom: 20px; }}
    </style>
</head>
<body>
    <div class=""icon"">📄</div>
    <p>Cannot preview this file type</p>
    <p>{Path.GetExtension(filePath)}</p>
</body>
</html>";
    }

    private string GetErrorContent(string message)
    {
        return $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; padding: 40px; text-align: center; color: #666; }}
        .icon {{ font-size: 64px; margin-bottom: 20px; }}
    </style>
</head>
<body>
    <div class=""icon"">⚠️</div>
    <p>{message}</p>
</body>
</html>";
    }
}
