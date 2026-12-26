using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using Avalonia.Media;
using MacExplorer.Services;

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

    private GitFileStatus _gitStatus;
    private IReadOnlyList<FinderTag> _tags = Array.Empty<FinderTag>();
    private FolderSize? _measuredSize;
    private bool _isMeasuring;

    public GitFileStatus GitStatus
    {
        get => _gitStatus;
        set
        {
            if (_gitStatus == value) return;
            _gitStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GitBadge));
            OnPropertyChanged(nameof(GitBrush));
            OnPropertyChanged(nameof(HasMarks));
        }
    }
    public string? GitBadge => GitStatus switch
    {
        GitFileStatus.Modified => "M", GitFileStatus.Added => "A", GitFileStatus.Untracked => "U",
        GitFileStatus.Ignored => "I", GitFileStatus.Conflicted => "C", _ => null
    };
    public IBrush? GitBrush => GitStatus == GitFileStatus.None ? null : Brush.Parse(GitStatus switch
    {
        GitFileStatus.Modified => "#C98A1B", GitFileStatus.Added or GitFileStatus.Untracked => "#2E9E4F",
        GitFileStatus.Conflicted => "#D9434E", _ => "#8A8F98"
    });

    public IReadOnlyList<FinderTag> Tags
    {
        get => _tags;
        set
        {
            if (System.Linq.Enumerable.SequenceEqual(_tags, value)) return;
            _tags = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasMarks));
        }
    }
    public bool HasMarks => GitStatus != GitFileStatus.None || Tags.Count > 0;

    /// <summary>Total size of a folder's contents, once measured. Also sets <see cref="Size"/> so it sorts.</summary>
    public FolderSize? MeasuredSize
    {
        get => _measuredSize;
        set
        {
            if (_measuredSize == value) return;
            _measuredSize = value;
            Size = value?.Bytes ?? 0;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SizeText));
            OnPropertyChanged(nameof(SizeNote));
        }
    }
    public bool IsMeasuring
    {
        get => _isMeasuring;
        set
        {
            if (_isMeasuring == value) return;
            _isMeasuring = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SizeText));
        }
    }
    /// <summary>The Size column. A leading ≥ means part of the folder could not be read.</summary>
    public string SizeText => !IsFolder ? FormatBytes(Size) : MeasuredSize is { } size
        ? (size.UnreadableFolders > 0 ? "≥ " : string.Empty) + FormatBytes(size.Bytes) : IsMeasuring ? "…" : string.Empty;
    public string? SizeNote => MeasuredSize is { UnreadableFolders: > 0 and var count } ? $"{count} folder(s) could not be read" : null;

    public static string FormatBytes(long bytes)
    {
        double size = Math.Max(0, bytes);
        string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size.ToString(unit == 0 ? "N0" : "N1")} {units[unit]}";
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
                OnPropertyChanged(nameof(SizeText));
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

    /// <summary>The folder of a search result, relative to the searched folder. Empty for items directly in it.</summary>
    public string Location { get; set; } = string.Empty;
    public string NameHint => Location.Length == 0 ? Name : $"{Name}\n{Path}";

    public bool IsFolder { get; protected set; }
    public bool IsPackage { get; protected set; }
    public bool OpensAsFolder => IsFolder && !IsPackage;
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
