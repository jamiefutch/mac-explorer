using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace MacExplorer.Models;

/// <summary>
/// Base class for file system objects (files and directories)
/// Implements INotifyPropertyChanged for UI binding
/// </summary>
public abstract class FileSystemObject : INotifyPropertyChanged
{
    private string? _name;
    private string? _path;
    private long _size;
    private string? _type;
    private DateTime _dateModified;
    private DateTime _dateCreated;
    private DateTime _dateAccessed;
    private FileAttributes _attributes;
    private bool _isReadOnly;
    private bool _isHidden;
    private bool _isSystem;
    private string? _icon;
    private bool _isSelected;
    private bool _isExpanded;
    private bool _isCut;

    public bool IsCut
    {
        get => _isCut;
        set
        {
            if (_isCut != value)
            {
                _isCut = value;
                OnPropertyChanged();
            }
        }
    }

    public string Name
    {
        get => _name ?? string.Empty;
        set
        {
            if (_name != value)
            {
                _name = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Path));
            }
        }
    }

    public string Path
    {
        get => _path ?? string.Empty;
        set
        {
            if (_path != value)
            {
                _path = value;
                OnPropertyChanged();
            }
        }
    }

    public long Size
    {
        get => _size;
        set
        {
            if (_size != value)
            {
                _size = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplaySize));
            }
        }
    }

    public string Type
    {
        get => _type ?? string.Empty;
        set
        {
            if (_type != value)
            {
                _type = value;
                OnPropertyChanged();
            }
        }
    }

    public DateTime DateModified
    {
        get => _dateModified;
        set
        {
            if (_dateModified != value)
            {
                _dateModified = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DateModifiedText));
            }
        }
    }

    public DateTime DateCreated
    {
        get => _dateCreated;
        set
        {
            if (_dateCreated != value)
            {
                _dateCreated = value;
                OnPropertyChanged();
            }
        }
    }

    public DateTime DateAccessed
    {
        get => _dateAccessed;
        set
        {
            if (_dateAccessed != value)
            {
                _dateAccessed = value;
                OnPropertyChanged();
            }
        }
    }

    public FileAttributes Attributes
    {
        get => _attributes;
        set
        {
            if (_attributes != value)
            {
                _attributes = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly != value)
            {
                _isReadOnly = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsHidden
    {
        get => _isHidden;
        set
        {
            if (_isHidden != value)
            {
                _isHidden = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsSystem
    {
        get => _isSystem;
        set
        {
            if (_isSystem != value)
            {
                _isSystem = value;
                OnPropertyChanged();
            }
        }
    }

    public string Icon
    {
        get => _icon ?? string.Empty;
        set
        {
            if (_icon != value)
            {
                _icon = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded != value)
            {
                _isExpanded = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsFolder { get; protected set; }
    public bool IsFile { get; protected set; }

    public string Extension { get; protected set; } = string.Empty;

    public bool CanPreview { get; set; }

    public string DisplaySize => IsFolder ? "—" : GetFormattedSize();
    public string DateModifiedText => DateModified == default ? "—" : DateModified.ToString("MMM d, yyyy HH:mm");
    public string IconKey => IsFolder ? "folder" : "file";
    public bool HasImagePreview => IsFile && (Extension is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp");

    public override string ToString() => Name;

    public string GetFormattedSize()
    {
        if (Size < 1024)
            return $"{Size} B";
        if (Size < 1024 * 1024)
            return $"{Size / 1024.0:F1} KB";
        if (Size < 1024 * 1024 * 1024)
            return $"{Size / (1024.0 * 1024.0):F1} MB";
        return $"{Size / (1024.0 * 1024.0 * 1024.0):F1} GB";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
