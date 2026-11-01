using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>
/// Implementation of preview service
/// </summary>
public class PreviewService : IPreviewService
{
    private string? _currentPreviewPath;

    public async Task<string> GetPreviewHtmlAsync(string filePath)
    {
        if (string.IsNullOrEmpty(filePath))
            throw new ArgumentException("File path cannot be null or empty", nameof(filePath));

        if (!File.Exists(filePath))
            throw new FileNotFoundException("File does not exist", filePath);

        _currentPreviewPath = filePath;

        var extension = Path.GetExtension(filePath).ToLowerInvariant();

        return extension switch
        {
            ".txt" or ".rtf" or ".md" or ".log" or ".csv" or ".json" or ".xml" or ".html" or ".css" => await GetTextPreview(filePath),
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" => await GetImagePreview(filePath),
            ".pdf" => await GetPDFPreview(filePath),
            ".mp3" or ".wav" => await GetAudioPreview(filePath),
            ".mp4" or ".mov" or ".avi" => await GetVideoPreview(filePath),
            _ => await GetDefaultPreview(filePath)
        };
    }

    public async Task<bool> CanPreviewAsync(string filePath)
    {
        if (string.IsNullOrEmpty(filePath))
            return false;

        if (!File.Exists(filePath))
            return false;

        var extension = Path.GetExtension(filePath).ToLowerInvariant();

        return extension switch
        {
            ".txt" or ".rtf" or ".md" or ".log" or ".csv" or ".json" or ".xml" or ".html" or ".css" => true,
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" => true,
            ".pdf" => true,
            ".mp3" or ".wav" => true,
            ".mp4" or ".mov" or ".avi" => true,
            _ => false
        };
    }

    public async Task ClosePreviewAsync()
    {
        _currentPreviewPath = null;
    }

    public PreviewType GetPreviewType(string filePath)
    {
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            return PreviewType.None;

        var extension = Path.GetExtension(filePath).ToLowerInvariant();

        return extension switch
        {
            ".txt" or ".rtf" or ".md" or ".log" or ".csv" or ".json" or ".xml" or ".html" or ".css" => PreviewType.Text,
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" => PreviewType.Image,
            ".pdf" => PreviewType.PDF,
            ".mp3" or ".wav" => PreviewType.Audio,
            ".mp4" or ".mov" or ".avi" => PreviewType.Video,
            _ => PreviewType.None
        };
    }

    private async Task<string> GetTextPreview(string filePath)
    {
        try
        {
            var content = await File.ReadAllTextAsync(filePath);
            var html = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; padding: 20px; white-space: pre-wrap; }}
        pre {{ margin: 0; }}
    </style>
</head>
<body>
    <pre>{content}</pre>
</body>
</html>";
            return html;
        }
        catch
        {
            return GetDefaultPreviewContent("Unable to preview text file");
        }
    }

    private async Task<string> GetImagePreview(string filePath)
    {
        var html = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ margin: 0; padding: 0; background: #f0f0f0; display: flex; align-items: center; justify-content: center; min-height: 100vh; }}
        img {{ max-width: 100%; max-height: 100vh; object-fit: contain; }}
    </style>
</head>
<body>
    <img src=""file://{filePath}"" alt=""Image preview"">
</body>
</html>";
        return html;
    }

    private async Task<string> GetPDFPreview(string filePath)
    {
        var html = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ margin: 0; padding: 0; }}
        embed, object {{ width: 100%; height: 100vh; }}
    </style>
</head>
<body>
    <embed src=""file://{filePath}"" type=""application/pdf"">
</body>
</html>";
        return html;
    }

    private async Task<string> GetAudioPreview(string filePath)
    {
        var html = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ margin: 0; padding: 20px; background: #f0f0f0; display: flex; align-items: center; justify-content: center; min-height: 100vh; }}
        audio {{ width: 100%; max-width: 600px; }}
    </style>
</head>
<body>
    <audio controls>
        <source src=""file://{filePath}"" type=""audio/mpeg"">
        Your browser does not support the audio element.
    </audio>
</body>
</html>";
        return html;
    }

    private async Task<string> GetVideoPreview(string filePath)
    {
        var html = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ margin: 0; padding: 20px; background: #000; display: flex; align-items: center; justify-content: center; min-height: 100vh; }}
        video {{ width: 100%; max-width: 800px; max-height: 80vh; }}
    </style>
</head>
<body>
    <video controls>
        <source src=""file://{filePath}"" type=""video/mp4"">
        Your browser does not support the video tag.
    </video>
</body>
</html>";
        return html;
    }

    private async Task<string> GetDefaultPreview(string filePath)
    {
        return GetDefaultPreviewContent($"Cannot preview this file type: {Path.GetExtension(filePath)}");
    }

    private string GetDefaultPreviewContent(string message)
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
    <p>{message}</p>
</body>
</html>";
    }
}
