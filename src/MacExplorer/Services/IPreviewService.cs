using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>
/// Interface for preview service
/// </summary>
public interface IPreviewService
{
    /// <summary>
    /// Get preview HTML for a file
    /// </summary>
    Task<string> GetPreviewHtmlAsync(string filePath);

    /// <summary>
    /// Check if a file can be previewed
    /// </summary>
    Task<bool> CanPreviewAsync(string filePath);

    /// <summary>
    /// Close current preview
    /// </summary>
    Task ClosePreviewAsync();

    /// <summary>
    /// Get preview type for a file
    /// </summary>
    PreviewType GetPreviewType(string filePath);
}

public enum PreviewType
{
    None,
    Text,
    Image,
    PDF,
    Audio,
    Video,
    WebView
}
