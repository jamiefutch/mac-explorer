using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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

/// <summary>Shows one archive and runs the work on archives, which closing the window has to stop first.</summary>
internal sealed class ArchiveWindow(Window owner, Func<IReadOnlyList<string>, Task<bool>> confirmDelete)
{
    private Action? _cancelOperations;
    private readonly Dictionary<Task, CancellationTokenSource> _work = new();
    private Window? _dialog;
    public event EventHandler? BusyChanged;

    public void CancelOperations() => _cancelOperations?.Invoke();
    public bool IsBusy => _work.Count > 0;

    public async Task<bool> StopAsync()
    {
        if (!IsBusy) return false;
        var work = _work.Keys.ToArray();
        foreach (var cancellation in _work.Values.ToArray()) cancellation.Cancel();
        await Task.WhenAll(work)
            .ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (_dialog is not null && work.Any(task => task.IsFaulted)) return true;
        _dialog?.Close();
        return false;
    }

    private async Task RunAsync(string title, Func<IProgress<ArchiveProgress>, CancellationToken, Task> action)
    {
        using var cancellation = new CancellationTokenSource();
        var work = ShowProgressAsync(title, async (progress, cancelled) =>
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token, cancelled);
            await action(progress, either.Token);
            return true;
        });
        _work.Add(work, cancellation);
        BusyChanged?.Invoke(this, EventArgs.Empty);
        try { await work; }
        finally
        {
            _work.Remove(work);
            BusyChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task ShowAsync(string archivePath, IArchiveService archive)
    {
        var dialog = Create($"Archive — {Path.GetFileName(archivePath)}");
        dialog.SizeToContent = SizeToContent.Manual;
        dialog.CanResize = true;
        dialog.Width = 820;
        dialog.Height = 560;
        dialog.MinWidth = 560;
        dialog.MinHeight = 360;
        var status = new TextBlock { Text = "Loading archive…", TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var install = new Button { Content = "Install 7-Zip", MinWidth = 120, IsVisible = false };
        install.Classes.Add("primary");
        var search = new TextBox { PlaceholderText = "Search archive", Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        var up = new Button { Content = "Up", MinWidth = 64 };
        var extract = new Button { Content = "Extract…", MinWidth = 88 };
        var extractAll = new Button { Content = "Extract all…", MinWidth = 104 };
        var addFiles = new Button { Content = "Add files…", MinWidth = 96 };
        var addFolder = new Button { Content = "Add folder…", MinWidth = 104 };
        var delete = new Button { Content = "Delete", MinWidth = 88 };
        if (!ArchiveFormats.CanEdit(archivePath))
        {
            foreach (var button in new[] { addFiles, addFolder, delete })
            {
                button.IsEnabled = false;
                ToolTip.SetTip(button, $"{Path.GetFileName(archivePath)} can only be extracted. Only .7z and .zip archives can be changed.");
                ToolTip.SetShowOnDisabled(button, true);
            }
        }
        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true, MinWidth = 88 };
        var list = new ListBox { SelectionMode = SelectionMode.Multiple };
        var entries = new ObservableCollection<ArchiveEntry>();
        list.ItemsSource = entries;
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ArchiveEntry>((entry, _) =>
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,96,70") };
            grid.Children.Add(new TextBlock
            {
                Text = entry is null ? string.Empty : $"{entry.Path}{(entry.IsDirectory ? "/" : string.Empty)}",
                TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
            });
            if (entry is null) return grid;
            var size = new TextBlock { Text = entry.IsDirectory ? "Folder" : FormatSize(entry.Size), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(size, 1);
            grid.Children.Add(size);
            var encrypted = new TextBlock { Text = entry.IsEncrypted ? "Encrypted" : string.Empty, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(encrypted, 2);
            grid.Children.Add(encrypted);
            return grid;
        }, true);

        var password = new ArchivePassword((wasWrong, token) => ArchivePrompts.AskPasswordAsync(dialog, archivePath, wasWrong, token));
        var allEntries = new List<ArchiveEntry>();
        var currentFolder = string.Empty;
        var busy = false;

        void RefreshVisible()
        {
            entries.Clear();
            var query = search.Text?.Trim() ?? string.Empty;
            var visible = allEntries.Where(entry =>
                (string.IsNullOrWhiteSpace(currentFolder)
                    || entry.Path.StartsWith(currentFolder + "/", StringComparison.OrdinalIgnoreCase))
                && (string.IsNullOrWhiteSpace(query)
                    || entry.Path.Contains(query, StringComparison.OrdinalIgnoreCase)));
            foreach (var entry in visible)
                entries.Add(entry);
            up.IsEnabled = !string.IsNullOrWhiteSpace(currentFolder) && !busy;
            status.Text = $"{entries.Count} entries";
        }

        search.TextChanged += (_, _) => RefreshVisible();
        up.Click += (_, _) =>
        {
            var slash = currentFolder.LastIndexOf('/');
            currentFolder = slash >= 0 ? currentFolder[..slash] : string.Empty;
            RefreshVisible();
        };
        list.DoubleTapped += async (_, _) =>
        {
            if (list.SelectedItem is not ArchiveEntry selected || !selected.IsDirectory) return;
            currentFolder = selected.Path.TrimEnd('/');
            RefreshVisible();
        };

        close.Click += (_, _) => dialog.Close();

        void ShowError(Exception exception)
        {
            status.Text = exception.Message;
            install.IsVisible |= exception is ArchiveToolRequiredException;
        }

        async Task LoadAsync()
        {
            if (!archive.IsAvailable && !ArchiveFormats.IsZip(archivePath))
            {
                status.Text = archive.DetectionMessage;
                install.IsVisible = true;
                return;
            }
            install.IsVisible = false;
            busy = true;
            status.Text = "Loading archive…";
            Exception? error = null;
            try
            {
                var info = await archive.ListAsync(archivePath, password: password);
                allEntries.Clear();
                allEntries.AddRange(info.Entries);
                currentFolder = string.Empty;
                RefreshVisible();
            }
            catch (OperationCanceledException) { error = new InvalidOperationException("The archive cannot be shown without its password. Close this window and open the archive again to enter it."); }
            catch (Exception ex) { error = ex; }
            busy = false;
            RefreshVisible();
            if (error is not null) ShowError(error);
        }

        install.Click += async (_, _) =>
        {
            install.IsEnabled = false;
            status.Text = "Installing 7-Zip…";
            var result = await archive.InstallAsync(new Progress<string>(line => status.Text = line));
            status.Text = result.Message;
            install.IsEnabled = true;
            if (result.Success) await LoadAsync();
        };

        var actions = new StackPanel { Spacing = 6, MinWidth = 140, Children = { extract, extractAll, addFiles, addFolder, delete } };

        async Task WorkAsync(string title, Func<IProgress<ArchiveProgress>, CancellationToken, Task> action)
        {
            actions.IsEnabled = false;
            try { await RunAsync(title, action); }
            finally { actions.IsEnabled = true; }
        }

        async Task ExtractAsync(string[]? selected)
        {
            var destination = await ArchivePrompts.AskDestinationAsync(owner, ArchiveFormats.WithoutExtension(archivePath));
            if (string.IsNullOrWhiteSpace(destination)) return;
            try
            {
                var message = string.Empty;
                await WorkAsync("Extracting archive", async (progress, token) =>
                    message = (await archive.ExtractAsync(archivePath, selected, destination, (existing, stop) => ConflictDialog.ResolveArchiveAsync(owner, existing, stop), progress, token, password)).Message);
                status.Text = message;
            }
            catch (OperationCanceledException) { status.Text = "Extraction cancelled"; }
            catch (Exception ex) { ShowError(ex); }
        }

        extract.Click += async (_, _) =>
        {
            var selected = (list.SelectedItems ?? Array.Empty<object>())
                .Cast<ArchiveEntry>().Select(entry => entry.Path).ToArray();
            if (selected.Length > 0) await ExtractAsync(selected);
        };
        extractAll.Click += async (_, _) => await ExtractAsync(null);

        async Task AddSourcesAsync(bool folderOnly)
        {
            IReadOnlyList<string> sources;
            if (folderOnly)
            {
                var folders = await dialog.StorageProvider.OpenFolderPickerAsync(
                    new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Choose folder to add", AllowMultiple = true });
                sources = folders.Select(folder => folder.Path.LocalPath).Where(path => !string.IsNullOrWhiteSpace(path)).ToArray();
            }
            else
            {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(
                    new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Choose files to add", AllowMultiple = true });
                sources = files.Select(file => file.Path.LocalPath).Where(path => !string.IsNullOrWhiteSpace(path)).ToArray();
            }
            if (sources.Count == 0) return;
            try
            {
                await WorkAsync("Adding to archive", (progress, token) => archive.AddAsync(archivePath, sources, progress, token, password));
                allEntries = (await archive.ListAsync(archivePath, password: password)).Entries.ToList();
                RefreshVisible();
                var names = sources.Select(source => Path.GetFileName(source.TrimEnd('/'))).ToArray();
                var isExposed = allEntries.Any(entry => entry.IsEncrypted)
                    && allEntries.Any(entry => entry is { IsEncrypted: false, IsDirectory: false, Size: > 0 } && ArchivePaths.IsSelected(entry.Path, names));
                status.Text = isExposed ? "Archive updated. The added files are not protected by the password." : "Archive updated";
            }
            catch (OperationCanceledException) { status.Text = "Cancelled. The archive was not changed."; }
            catch (Exception ex) { ShowError(ex); }
        }

        addFiles.Click += async (_, _) => await AddSourcesAsync(false);
        addFolder.Click += async (_, _) => await AddSourcesAsync(true);
        delete.Click += async (_, _) =>
        {
            var selected = (list.SelectedItems ?? Array.Empty<object>())
                .Cast<ArchiveEntry>().Select(entry => entry.Path).ToArray();
            if (selected.Length == 0) return;
            if (!await confirmDelete(selected)) return;
            try
            {
                await WorkAsync("Deleting from archive", (progress, token) => archive.DeleteAsync(archivePath, selected, progress, token, password));
                allEntries = (await archive.ListAsync(archivePath, password: password)).Entries.ToList();
                RefreshVisible();
                status.Text = "Archive entries deleted";
            }
            catch (OperationCanceledException) { status.Text = "Cancelled. The archive was not changed."; }
            catch (Exception ex) { ShowError(ex); }
        };

        actions.Classes.Add("actions");
        up.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(up, 1);
        Grid.SetRow(list, 1);
        Grid.SetRow(actions, 1);
        Grid.SetColumn(actions, 1);
        Grid.SetColumn(install, 1);
        Grid.SetColumn(close, 2);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8, Children = { status, install, close } };
        Grid.SetRow(footer, 2);
        Grid.SetColumnSpan(footer, 2);
        dialog.Content = new Grid
        {
            Margin = new Thickness(16),
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            RowSpacing = 10,
            ColumnSpacing = 10,
            Children = { search, up, list, actions, footer }
        };
        dialog.Opened += async (_, _) => await LoadAsync();
        _dialog = dialog;
        try { await dialog.ShowDialog(owner); }
        finally { _dialog = null; }
    }

    public async Task<TResult> ShowProgressAsync<TResult>(
        string title,
        Func<IProgress<ArchiveProgress>, CancellationToken, Task<TResult>> workAsync)
    {
        var dialog = Create(title);
        dialog.Width = 440;
        var cts = new CancellationTokenSource();
        var statusText = new TextBlock
        {
            Text = title,
            FontWeight = Avalonia.Media.FontWeight.Medium,
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
        };
        var currentFileText = new TextBlock
        {
            Text = string.Empty,
            FontSize = 11,
            Opacity = 0.7,
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
        };
        var countText = new TextBlock
        {
            Text = string.Empty,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Right,
            Opacity = 0.7
        };
        var progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Height = 16,
            IsIndeterminate = true
        };
        var cancel = new Button
        {
            Content = "Cancel",
            IsCancel = true,
            MinWidth = 88,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var cancelled = false;
        void DoCancel()
        {
            if (cancelled) return;
            cancelled = true;
            cancel.IsEnabled = false;
            cancel.Content = "Cancelling…";
            statusText.Text = "Cancelling…";
            cts.Cancel();
        }

        cancel.Click += (_, _) => DoCancel();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; DoCancel(); }
        };
        dialog.Closed += (_, _) => DoCancel();

        var infoGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { currentFileText }
        };
        Grid.SetColumn(countText, 1);
        infoGrid.Children.Add(countText);

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                statusText,
                progressBar,
                infoGrid,
                cancel
            }
        };

        var progress = new Progress<ArchiveProgress>(value =>
        {
            if (cancelled) return;
            currentFileText.Text = value.Message;
            countText.Text = value.Percent is { } percent ? $"{percent}%" : string.Empty;
            progressBar.IsIndeterminate = value.Percent is null;
            progressBar.Value = value.Percent ?? 0;
        });

        dialog.Show(_dialog ?? owner);
        _cancelOperations += DoCancel;
        try
        {
            return await workAsync(progress, cts.Token);
        }
        finally
        {
            _cancelOperations -= DoCancel;
            dialog.Close();
            cts.Dispose();
        }
    }

    private static string FormatSize(long size) => size switch
    {
        < 1024 => $"{size} B",
        < 1024 * 1024 => $"{size / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{size / (1024.0 * 1024):F1} MB",
        _ => $"{size / (1024.0 * 1024 * 1024):F1} GB"
    };
}
