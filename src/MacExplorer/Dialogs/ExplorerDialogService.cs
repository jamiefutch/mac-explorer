using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using MacExplorer.Models;
using MacExplorer.Services;
using static MacExplorer.Dialogs.DialogWindow;

namespace MacExplorer.Dialogs;

public sealed partial class ExplorerDialogService : IExplorerDialogService
{
    private readonly Window _owner;
    private readonly ArchiveWindow _archives;

    public ExplorerDialogService(Window owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _archives = new ArchiveWindow(owner, ConfirmPermanentDeleteAsync);
    }

    public event EventHandler? ArchiveBusyChanged
    {
        add => _archives.BusyChanged += value;
        remove => _archives.BusyChanged -= value;
    }

    public bool IsClosed => !_owner.IsVisible;
    public bool IsArchiveBusy => _archives.IsBusy;
    public void CancelOperations() => _archives.CancelOperations();
    public Task<bool> StopArchiveAsync() => _archives.StopAsync();
    public Task ShowArchiveAsync(string archivePath, IArchiveService archive) => _archives.ShowAsync(archivePath, archive);
    public Task<TResult> ShowOperationProgressAsync<TResult>(string title, Func<IProgress<ArchiveProgress>, CancellationToken, Task<TResult>> workAsync) =>
        _archives.ShowProgressAsync(title, workAsync);

    public Task EditNameAsync(string title, string initialName, string acceptLabel, Func<string, Task> apply) =>
        NameDialog.EditNameAsync(_owner, title, initialName, acceptLabel, apply);
    public Task BatchRenameAsync(IReadOnlyList<string> paths, Func<IReadOnlyList<BatchRenameItem>, Task> apply) => BatchRenameDialog.ShowAsync(_owner, paths, apply);
    public Task<string?> PickFolderAsync(IReadOnlyList<string> folders, Action clearRecent) => FolderPicker.PickFolderAsync(_owner, folders, clearRecent);
    public Task<string?> ShowDiskUsageAsync(string folder) => DiskUsageDialog.ShowAsync(_owner, folder);
    public Task<PasteConflictDecision?> ResolveConflictAsync(PasteConflict conflict, CancellationToken cancellationToken) =>
        ConflictDialog.ResolveAsync(_owner, conflict, cancellationToken);
    public Task<PasteConflictAction> ResolveArchiveConflictsAsync(IReadOnlyList<string> existing, CancellationToken cancellationToken) =>
        ConflictDialog.ResolveArchiveAsync(_owner, existing, cancellationToken);
    public Task<string?> PromptArchiveDestinationAsync(string initialPath) => ArchivePrompts.AskDestinationAsync(_owner, initialPath);
    public Task<string?> PromptArchivePasswordAsync(string archivePath, bool wasWrong, CancellationToken cancellationToken) =>
        ArchivePrompts.AskPasswordAsync(_owner, archivePath, wasWrong, cancellationToken);
    public Task<ArchiveCreationOptions?> PromptArchiveCreationAsync(string initialName, bool zipOnly) => ArchivePrompts.AskCreationAsync(_owner, initialName, zipOnly);

    public async Task<string?> PickApplicationAsync()
    {
        var storage = _owner.StorageProvider;
        var files = await storage.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Choose an application", AllowMultiple = false,
            SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(new Uri("file:///Applications")),
            FileTypeFilter = new[]
            {
                new Avalonia.Platform.Storage.FilePickerFileType("Applications")
                {
                    Patterns = new[] { "*.app" }, AppleUniformTypeIdentifiers = new[] { "com.apple.application" }
                }
            }
        });
        return files.FirstOrDefault()?.Path.LocalPath.TrimEnd('/');
    }

    public async Task<bool> ConfirmPermanentDeleteAsync(IReadOnlyList<string> paths)
    {
        var dialog = Create("Permanently delete items?");
        var cancel = new Button { Content = "Cancel", IsCancel = true, IsDefault = true, MinWidth = 88 };
        var delete = new Button { Content = "Delete permanently", MinWidth = 140 };
        delete.Classes.Add("danger");
        cancel.Click += (_, _) => dialog.Close(false);
        delete.Click += (_, _) => dialog.Close(true);
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(false); } };
        var names = paths.Count == 1 ? $"“{Path.GetFileName(paths[0])}”" : $"{paths.Count} selected items";
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 18,
            Children = { new TextBlock { Text = $"Permanently delete {names}?\n\nItems will not be moved to Trash. This action cannot be undone.", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, delete } } }
        };
        dialog.Opened += (_, _) => cancel.Focus();
        return await dialog.ShowDialog<bool>(_owner);
    }

    public async Task ConfirmStopOperationsAsync(StopOperationScope scope, bool copying, Action onStop)
    {
        var heading = copying ? "Files are still being copied." : "A file operation is still running.";
        var dialog = Create(heading.TrimEnd('.'));
        var action = scope switch
        {
            StopOperationScope.Window => "close this window",
            _ => "quit Mac Explorer"
        };
        var keep = new Button { Content = "Keep Open", IsCancel = true, IsDefault = true, MinWidth = 88 };
        var stop = new Button { Content = scope == StopOperationScope.Application ? "Stop and Quit" : "Stop and Close", MinWidth = 120 };
        stop.Classes.Add("danger");
        keep.Click += (_, _) => dialog.Close();
        stop.Click += (_, _) => { onStop(); dialog.Close(); };
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); } };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 18,
            Children =
            {
                new TextBlock { Text = heading, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock
                {
                    Text = $"If you {action} now, the {(copying ? "copy" : "operation")} will stop and may be incomplete.",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { keep, stop } }
            }
        };
        dialog.Opened += (_, _) => keep.Focus();
        await dialog.ShowDialog(_owner);
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        var dialog = Create(title);
        var close = new Button { Content = "OK", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => dialog.Close();
        var text = new SelectableTextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        TextSelectionGroup.Attach(dialog, new[] { text });
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 18, Children = { text, close } };
        await dialog.ShowDialog(_owner);
    }
}
