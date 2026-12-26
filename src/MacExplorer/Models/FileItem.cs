using System;
using System.IO;

namespace MacExplorer.Models;

/// <summary>
/// Represents a file in the file system
/// </summary>
public class FileItem : FileSystemObject
{
    public FileItem(string path)
    {
        Path = path;
        IsFile = true;
        IsFolder = false;
        LoadFileInfo();
    }

    public FileItem(FileInfo info)
    {
        Path = info.FullName;
        IsFile = true;
        IsFolder = false;
        LoadFileInfo(info);
    }

    public FileItem(string name, string path, long size, string type, DateTime dateModified, DateTime dateCreated, DateTime dateAccessed, FileAttributes attributes)
    {
        Name = name;
        Path = path;
        Size = size;
        Type = type;
        DateModified = dateModified;
        DateCreated = dateCreated;
        DateAccessed = dateAccessed;
        Attributes = attributes;
        IsFile = true;
        IsFolder = false;
        LoadFileInfo();
    }

    private void LoadFileInfo(FileInfo? listed = null)
    {
        // Set default values first
        if (string.IsNullOrEmpty(Path))
        {
            Name = "";
            Extension = "";
            Type = "Unknown File";
            CanPreview = false;
            Icon = "file_generic";
            return;
        }

        // Always set extension from path
        Extension = System.IO.Path.GetExtension(Path).ToLowerInvariant();

        try
        {
            var fileInfo = listed ?? new FileInfo(Path);
            if (!fileInfo.Exists)
            {
                // File doesn't exist - use defaults
                Name = System.IO.Path.GetFileName(Path);
                Type = "Unknown File";
                CanPreview = false;
                Icon = "file_generic";
                return;
            }

            Name = fileInfo.Name;
            Size = fileInfo.Length;
            DateModified = fileInfo.LastWriteTime;
            DateCreated = fileInfo.CreationTime;
            DateAccessed = fileInfo.LastAccessTime;
            Attributes = fileInfo.Attributes;
            IsReadOnly = fileInfo.IsReadOnly;
            IsHidden = (Attributes & FileAttributes.Hidden) == FileAttributes.Hidden || Name.StartsWith('.');
            IsSystem = (Attributes & FileAttributes.System) == FileAttributes.System;

            Type = GetFileType(Extension);
            CanPreview = CanPreviewFile(Extension);
            Icon = GetFileIcon(Extension);
        }
        catch
        {
            // If we can't read file info, use defaults
            Name = System.IO.Path.GetFileName(Path);
            Type = "Unknown File";
            CanPreview = false;
            Icon = "file_generic";
        }
    }

    private string GetFileType(string extension)
    {
        return extension switch
        {
            ".txt" => "Text Document",
            ".rtf" => "Rich Text Document",
            ".doc" => "Word Document",
            ".docx" => "Word Document",
            ".xls" => "Excel Spreadsheet",
            ".xlsx" => "Excel Spreadsheet",
            ".ppt" => "PowerPoint Presentation",
            ".pptx" => "PowerPoint Presentation",
            ".pdf" => "PDF Document",
            ".jpg" => "JPEG Image",
            ".jpeg" => "JPEG Image",
            ".png" => "PNG Image",
            ".gif" => "GIF Image",
            ".bmp" => "Bitmap Image",
            ".mp3" => "MP3 Audio",
            ".wav" => "Wave Audio",
            ".mp4" => "MP4 Video",
            ".mov" => "QuickTime Video",
            ".avi" => "AVI Video",
            ".zip" => "ZIP Archive",
            ".rar" => "RAR Archive",
            ".7z" => "7-Zip Archive",
            ".dmg" => "Disk Image",
            ".app" => "Application",
            ".sh" => "Shell Script",
            ".py" => "Python Script",
            ".cs" => "C# Source Code",
            ".js" => "JavaScript File",
            ".ts" => "TypeScript File",
            ".json" => "JSON File",
            ".xml" => "XML Document",
            ".html" => "HTML Document",
            ".css" => "CSS Document",
            ".md" => "Markdown Document",
            ".log" => "Log File",
            _ => "File"
        };
    }

    private bool CanPreviewFile(string extension)
    {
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

    private string GetFileIcon(string extension)
    {
        return extension switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" => "file_image",
            ".mp3" or ".wav" => "file_audio",
            ".mp4" or ".mov" or ".avi" => "file_video",
            ".pdf" => "file_pdf",
            ".txt" => "file_text",
            ".cs" => "file_csharp",
            ".js" => "file_javascript",
            ".ts" => "file_typescript",
            ".json" => "file_json",
            ".xml" => "file_xml",
            ".html" => "file_html",
            ".css" => "file_css",
            ".zip" or ".rar" or ".7z" => "file_archive",
            ".dmg" => "file_disk",
            ".app" => "file_application",
            _ => "file_generic"
        };
    }
}
