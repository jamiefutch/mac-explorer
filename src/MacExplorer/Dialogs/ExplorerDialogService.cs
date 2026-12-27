using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.Dialogs;

public sealed partial class ExplorerDialogService : IExplorerDialogService
{
    private readonly Window _owner;
    private Action? _cancelOperations;
    private readonly Dictionary<Task, CancellationTokenSource> _archiveWork = new();
    private Window? _archiveDialog;
    public event EventHandler? ArchiveBusyChanged;
    public ExplorerDialogService(Window owner) => _owner = owner ?? throw new ArgumentNullException(nameof(owner));

    private static Window Create(string title)
    {
        var window = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        window.Classes.Add("explorerDialog");
        window.Bind(Window.BackgroundProperty, window.GetResourceObservable("ExplorerSurfaceBrush"), Avalonia.Data.BindingPriority.Style);
        window.Bind(Window.ForegroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ExplorerTextBrush"));
        return window;
    }

    public async Task EditNameAsync(string title, string initialName, string acceptLabel, Func<string, Task> apply)
    {
        var dialog = Create(title);
        var input = new TextBox { Text = initialName };
        var error = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsVisible = false };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        var accept = new Button { Content = acceptLabel, IsDefault = true, MinWidth = 88 };
        error.Classes.Add("error");
        accept.Classes.Add("primary");
        var busy = false;
        cancel.Click += (_, _) => { if (!busy) dialog.Close(); };
        async Task ApplyAsync()
        {
            if (busy) return;
            try
            {
                var name = input.Text ?? string.Empty;
                ValidateName(name);
                busy = true;
                accept.IsEnabled = cancel.IsEnabled = input.IsEnabled = false;
                await apply(name);
                busy = false;
                dialog.Close();
            }
            catch (Exception ex)
            {
                error.Text = ex.Message;
                error.IsVisible = true;
                input.Focus();
            }
            finally
            {
                busy = false;
                accept.IsEnabled = cancel.IsEnabled = input.IsEnabled = true;
            }
        }
        accept.Click += async (_, _) => await ApplyAsync();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !busy) { e.Handled = true; dialog.Close(); }
        };
        dialog.Closing += (_, e) => { if (busy && !IsOwnerClosing(e)) e.Cancel = true; };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 14,
            Children = { new TextBlock { Text = title }, input, error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { cancel, accept } } }
        };
        dialog.Opened += (_, _) =>
        {
            // Defer focus and selection until the dialog has been laid out; Avalonia 12
            // delivers focus after Opened and resets any selection made before that.
            Dispatcher.UIThread.Post(() =>
            {
                input.Focus();
                input.SelectionStart = 0;
                var extension = Path.GetExtension(initialName);
                input.SelectionEnd = title == "Rename" && extension.Length > 0 ? initialName.Length - extension.Length : initialName.Length;
            }, DispatcherPriority.Input);
        };
        await dialog.ShowDialog(_owner);
    }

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

    /// <summary>Folder-name matches first, then matches anywhere in the path; each keeps the most recent first.</summary>
    internal static IReadOnlyList<string> MatchFolders(IReadOnlyList<string> folders, string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Matches(string value) => words.All(word => value.Contains(word, StringComparison.CurrentCultureIgnoreCase));
        return folders.Where(Matches).OrderBy(path => Matches(Path.GetFileName(path)) ? 0 : 1).ToArray();
    }

    public async Task<string?> PickFolderAsync(IReadOnlyList<string> folders, Action clearRecent)
    {
        var dialog = Create("Go to folder");
        dialog.Width = 560;
        var input = new TextBox { PlaceholderText = "Type part of a folder name" };
        Avalonia.Automation.AutomationProperties.SetName(input, "Folder name");
        var list = new ListBox { Height = 280, ItemsSource = folders, SelectedIndex = 0 };
        var clear = new Button { Content = "Clear recent folders" };
        input.TextChanged += (_, _) =>
        {
            list.ItemsSource = MatchFolders(folders, input.Text ?? string.Empty);
            list.SelectedIndex = 0;
        };
        void Accept() { if (list.SelectedItem is string folder) dialog.Close(folder); }
        list.DoubleTapped += (_, _) => Accept();
        clear.Click += (_, _) => { clearRecent(); dialog.Close(null); };
        // Tunnel, so the text box does not swallow the keys that drive the list.
        dialog.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) dialog.Close(null);
            else if (e.Key == Key.Enter && !clear.IsFocused) Accept();
            else if (e.Key == Key.Down && input.IsFocused) list.SelectedIndex = Math.Min(list.ItemCount - 1, list.SelectedIndex + 1);
            else if (e.Key == Key.Up && input.IsFocused) list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1);
            else return;
            if (list.SelectedItem is { } selected) list.ScrollIntoView(selected);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = { input, list, clear } };
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() => input.Focus(), DispatcherPriority.Input);
        return await dialog.ShowDialog<string?>(_owner);
    }

    public async Task<string?> ShowDiskUsageAsync(string folder)
    {
        var dialog = Create("Disk usage");
        dialog.Width = 640;
        var current = folder;
        CancellationTokenSource? measuring = null;
        long total = 0;
        var location = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontWeight = Avalonia.Media.FontWeight.SemiBold };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetName(status, "Disk usage status");
        var list = new ListBox { Height = 340 };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<DiskUsageEntry>((entry, _) =>
        {
            if (entry is null) return new TextBlock();
            var share = total == 0 ? 0 : entry.Bytes * 100d / total;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,120,50,90"), ColumnSpacing = 10 };
            void Add(Control control, int column) { Grid.SetColumn(control, column); control.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(control); }
            Add(new TextBlock { Text = entry.IsFolder ? entry.Name + "/" : entry.Name, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis }, 0);
            Add(new ProgressBar { Value = share, Height = 6, MinWidth = 0 }, 1);
            Add(new TextBlock { Text = $"{share:0}%", HorizontalAlignment = HorizontalAlignment.Right }, 2);
            Add(new TextBlock { Text = FileSystemObject.FormatBytes(entry.Bytes), HorizontalAlignment = HorizontalAlignment.Right }, 3);
            return row;
        });
        var up = new Button { Content = "Up" };
        var stop = new Button { Content = "Stop" };
        var open = new Button { Content = "Open Folder" };
        var close = new Button { Content = "Close", IsCancel = true };

        async Task MeasureAsync(string path)
        {
            measuring?.Cancel();
            var cancellation = measuring = new CancellationTokenSource();
            current = path;
            location.Text = path;
            list.ItemsSource = null;
            status.Text = "Measuring…";
            up.IsEnabled = Path.GetDirectoryName(path) is not null;
            stop.IsEnabled = true;
            var done = false;
            var progress = new Progress<string>(name =>
            {
                // Reports are queued, so late ones can arrive after the result.
                if (!done && !cancellation.IsCancellationRequested) status.Text = $"Measuring {name}…";
            });
            try
            {
                var usage = await FolderSizeService.MeasureChildrenAsync(path, progress, cancellation.Token);
                if (cancellation.IsCancellationRequested) return;
                total = usage.TotalBytes;
                list.ItemsSource = usage.Entries;
                list.SelectedIndex = 0;
                status.Text = $"{FileSystemObject.FormatBytes(total)} in {usage.Entries.Count} items"
                    + (usage.UnreadableFolders > 0 ? $"; {usage.UnreadableFolders} folder(s) could not be read, so the total is higher" : string.Empty);
            }
            catch (OperationCanceledException) { if (measuring == cancellation) status.Text = "Stopped."; }
            catch (Exception ex) { if (measuring == cancellation) status.Text = $"Could not measure this folder: {ex.Message}"; }
            finally
            {
                done = true;
                if (measuring == cancellation) stop.IsEnabled = false;
            }
        }
        void DrillIn() { if (list.SelectedItem is DiskUsageEntry { IsFolder: true } entry) _ = MeasureAsync(entry.Path); }
        list.DoubleTapped += (_, _) => DrillIn();
        list.KeyDown += (_, e) => { if (e.Key == Key.Enter) { DrillIn(); e.Handled = true; } };
        up.Click += (_, _) => { if (Path.GetDirectoryName(current) is { } parent) _ = MeasureAsync(parent); };
        stop.Click += (_, _) => measuring?.Cancel();
        open.Click += (_, _) => dialog.Close(current);
        close.Click += (_, _) => dialog.Close(null);
        dialog.Closed += (_, _) => measuring?.Cancel();
        dialog.Opened += (_, _) => _ = MeasureAsync(folder);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 12,
            Children =
            {
                location, status, list,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { up, stop, open, close }
                }
            }
        };
        return await dialog.ShowDialog<string?>(_owner);
    }

    public async Task BatchRenameAsync(IReadOnlyList<string> paths, Func<IReadOnlyList<BatchRenameItem>, Task> apply)
    {
        var dialog = Create($"Rename {paths.Count} items");
        dialog.Width = 620;
        var find = new TextBox { PlaceholderText = "Find" };
        var replace = new TextBox { PlaceholderText = "Replace with" };
        var prefix = new TextBox { PlaceholderText = "Add before name" };
        var suffix = new TextBox { PlaceholderText = "Add after name" };
        var number = new CheckBox { Content = "Number the items, starting at" };
        var start = new NumericUpDown { Minimum = 0, Maximum = 1_000_000, Value = 1, Increment = 1, FormatString = "0", Width = 130 };
        foreach (var (input, name) in new (Control, string)[] { (find, "Find"), (replace, "Replace with"),
            (prefix, "Add before name"), (suffix, "Add after name"), (start, "First number") })
            Avalonia.Automation.AutomationProperties.SetName(input, name);
        var preview = new ListBox { Height = 240 };
        preview.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<BatchRenameItem>((item, _) =>
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,24,*") };
            if (item is null) return row;
            var arrow = new TextBlock { Text = "→", HorizontalAlignment = HorizontalAlignment.Center };
            var renamed = new TextBlock
            {
                Text = item.Error is null ? item.NewName : $"{item.NewName} — {item.Error}",
                TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, Opacity = item.IsChanged ? 1 : 0.5
            };
            if (item.Error is not null) renamed.Classes.Add("error");
            Grid.SetColumn(arrow, 1);
            Grid.SetColumn(renamed, 2);
            row.Children.Add(new TextBlock { Text = item.OldName, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
            row.Children.Add(arrow);
            row.Children.Add(renamed);
            return row;
        });
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        var accept = new Button { Content = "Rename", IsDefault = true, MinWidth = 88 };
        accept.Classes.Add("primary");
        IReadOnlyList<BatchRenameItem> plan = Array.Empty<BatchRenameItem>();
        var busy = false;
        void Update()
        {
            plan = BatchRename.Plan(paths, new BatchRenameOptions(find.Text ?? "", replace.Text ?? "", prefix.Text ?? "",
                suffix.Text ?? "", number.IsChecked == true, (int)(start.Value ?? 1)));
            preview.ItemsSource = plan;
            var errors = plan.Count(item => item.Error is not null);
            var changed = plan.Count(item => item.IsChanged);
            status.Text = errors > 0 ? $"{errors} name(s) need attention." : $"{changed} of {plan.Count} items will be renamed.";
            accept.IsEnabled = !busy && errors == 0 && changed > 0;
        }
        foreach (var input in new[] { find, replace, prefix, suffix }) input.TextChanged += (_, _) => Update();
        number.IsCheckedChanged += (_, _) => Update();
        start.ValueChanged += (_, _) => Update();
        cancel.Click += (_, _) => dialog.Close();
        dialog.Closing += (_, e) => { if (busy && !IsOwnerClosing(e)) e.Cancel = true; };
        accept.Click += async (_, _) =>
        {
            if (busy) return;
            busy = true;
            accept.IsEnabled = cancel.IsEnabled = false;
            string? failure = null;
            try { await apply(plan); }
            catch (Exception ex) { failure = ex.Message; }
            busy = false;
            cancel.IsEnabled = true;
            if (failure is null) { dialog.Close(); return; }
            Update();
            status.Text = failure;
        };
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 8 };
        foreach (var (input, column, row) in new[] { (find, 0, 0), (replace, 1, 0), (prefix, 0, 1), (suffix, 1, 1) })
        {
            Grid.SetColumn(input, column);
            Grid.SetRow(input, row);
            fields.Children.Add(input);
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 12,
            Children =
            {
                fields,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { number, start } },
                preview, status,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { cancel, accept } }
            }
        };
        Update();
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() => find.Focus(), DispatcherPriority.Input);
        await dialog.ShowDialog(_owner);
    }

    public static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || Path.IsPathRooted(name)
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains('/') || name.Contains('\\'))
            throw new ArgumentException("Enter a single file or folder name, without path separators.");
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

    public void CancelOperations() => _cancelOperations?.Invoke();
    public bool IsClosed => !_owner.IsVisible;
    public bool IsArchiveBusy => _archiveWork.Count > 0;

    public async Task<bool> StopArchiveAsync()
    {
        if (!IsArchiveBusy) return false;
        var work = _archiveWork.Keys.ToArray();
        foreach (var cancellation in _archiveWork.Values.ToArray()) cancellation.Cancel();
        await Task.WhenAll(work)
            .ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (_archiveDialog is not null && work.Any(task => task.IsFaulted)) return true;
        _archiveDialog?.Close();
        return false;
    }

    private async Task RunArchiveAsync(string title, Func<IProgress<ArchiveProgress>, CancellationToken, Task> action)
    {
        using var cancellation = new CancellationTokenSource();
        var work = ShowOperationProgressAsync(title, async (progress, cancelled) =>
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token, cancelled);
            await action(progress, either.Token);
            return true;
        });
        _archiveWork.Add(work, cancellation);
        ArchiveBusyChanged?.Invoke(this, EventArgs.Empty);
        try { await work; }
        finally
        {
            _archiveWork.Remove(work);
            ArchiveBusyChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static bool IsOwnerClosing(WindowClosingEventArgs e) => e.CloseReason != WindowCloseReason.WindowClosing;

    public async Task<PasteConflictDecision?> ResolveConflictAsync(PasteConflict conflict, CancellationToken cancellationToken)
    {
        var applyToAll = new CheckBox { Content = "Apply to all remaining conflicts", IsVisible = conflict.RemainingCount > 1 };
        var action = await AskAboutConflictAsync("Item already exists",
            $"“{Path.GetFileName(conflict.DestinationPath)}” already exists in "
                + $"“{Path.GetFileName(Path.GetDirectoryName(conflict.DestinationPath))}”.\n\nReplace moves the existing item to Trash.",
            applyToAll, cancellationToken);
        return new PasteConflictDecision(action, action != PasteConflictAction.Cancel && applyToAll.IsChecked == true);
    }

    public Task<PasteConflictAction> ResolveArchiveConflictsAsync(IReadOnlyList<string> existing, CancellationToken cancellationToken)
    {
        var names = string.Join('\n', existing.Take(5)) + (existing.Count > 5 ? $"\nand {existing.Count - 5} more" : string.Empty);
        return AskAboutConflictAsync(existing.Count == 1 ? "File already exists" : "Files already exist",
            $"{(existing.Count == 1 ? "1 file already exists" : $"{existing.Count} files already exist")} in the destination:\n\n{names}"
                + "\n\nReplace overwrites the existing files. They are not moved to Trash.",
            null, cancellationToken);
    }

    private async Task<PasteConflictAction> AskAboutConflictAsync(string title, string message, CheckBox? option, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dialog = Create(title);
        dialog.Width = 520;
        Button Choice(string label, PasteConflictAction action)
        {
            var button = new Button { Content = label, MinWidth = 88, IsDefault = action == PasteConflictAction.KeepBoth };
            button.Click += (_, _) => dialog.Close(action);
            return button;
        }
        var cancel = Choice("Cancel", PasteConflictAction.Cancel);
        var keep = Choice("Keep both", PasteConflictAction.KeepBoth);
        keep.Classes.Add("primary");
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            dialog.Close(PasteConflictAction.Cancel);
        };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children =
            {
                new TextBlock
                {
                    Text = message,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                option ?? new Control { IsVisible = false },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
                    Children = { cancel, Choice("Skip", PasteConflictAction.Skip), Choice("Replace", PasteConflictAction.Replace), keep }
                }
            }
        };
        dialog.Opened += (_, _) => keep.Focus();
        // Cancelling the operation elsewhere, or closing the window, cancels rather than guessing.
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => dialog.Close()));
        return await dialog.ShowDialog<PasteConflictAction?>(_owner) ?? PasteConflictAction.Cancel;
    }

    private static string FormatSize(long size) => size switch
    {
        < 1024 => $"{size} B",
        < 1024 * 1024 => $"{size / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{size / (1024.0 * 1024):F1} MB",
        _ => $"{size / (1024.0 * 1024 * 1024):F1} GB"
    };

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

    public async Task<string?> PromptArchiveDestinationAsync(string initialPath)
    {
        var dialog = Create("Extract archive");
        dialog.Width = 560;
        var input = new TextBox { Text = initialPath };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        var accept = new Button { Content = "Extract", IsDefault = true, MinWidth = 88 };
        accept.Classes.Add("primary");
        var choose = new Button { Content = "Choose…", MinWidth = 88 };
        cancel.Click += (_, _) => dialog.Close((string?)null);
        choose.Click += async (_, _) =>
        {
            var folders = await dialog.StorageProvider.OpenFolderPickerAsync(
                new Avalonia.Platform.Storage.FolderPickerOpenOptions
                {
                    Title = "Choose extraction folder",
                    AllowMultiple = false
                });
            var folder = folders.FirstOrDefault()?.Path.LocalPath;
            if (!string.IsNullOrWhiteSpace(folder)) input.Text = folder;
        };
        accept.Click += (_, _) => dialog.Close(
            string.IsNullOrWhiteSpace(input.Text) ? null : input.Text.Trim());
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; dialog.Close((string?)null); }
        };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Destination folder", FontWeight = Avalonia.Media.FontWeight.SemiBold },
                input,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { choose, cancel, accept }
                }
            }
        };
        return await dialog.ShowDialog<string?>(_owner);
    }

    public async Task<string?> PromptArchivePasswordAsync(string archivePath, bool wasWrong, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dialog = Create("Archive password");
        dialog.Width = 440;
        var input = new TextBox { PasswordChar = '•' };
        var message = $"Enter the password for “{Path.GetFileName(archivePath)}”.";
        Avalonia.Automation.AutomationProperties.SetName(input, wasWrong ? $"The password was wrong. {message}" : message);
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        var accept = new Button { Content = "Open", IsDefault = true, IsEnabled = false, MinWidth = 88 };
        accept.Classes.Add("primary");
        input.TextChanged += (_, _) => accept.IsEnabled = !string.IsNullOrEmpty(input.Text);
        cancel.Click += (_, _) => dialog.Close((string?)null);
        accept.Click += (_, _) => dialog.Close(input.Text);
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; dialog.Close((string?)null); }
        };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "The password was wrong. Try again.", IsVisible = wasWrong, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                input,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
                    Children = { cancel, accept }
                }
            }
        };
        dialog.Opened += (_, _) => input.Focus();
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => dialog.Close((string?)null)));
        return await dialog.ShowDialog<string?>(_archiveDialog ?? _owner);
    }

    public async Task<ArchiveCreationOptions?> PromptArchiveCreationAsync(string initialName, bool zipOnly)
    {
        var dialog = Create("Create archive");
        dialog.Width = 560;
        var input = new TextBox { Text = initialName };
        var format = new ComboBox
        {
            MinWidth = 140,
            ItemsSource = new[] { "7-Zip (.7z)", "ZIP (.zip)" },
            SelectedIndex = zipOnly ? 1 : 0,
            IsEnabled = !zipOnly
        };
        if (zipOnly)
        {
            ToolTip.SetTip(format, "Other formats need 7-Zip. Open a .7z archive to install it.");
            ToolTip.SetShowOnDisabled(format, true);
        }
        var choose = new Button { Content = "Choose location…", MinWidth = 120 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        var accept = new Button { Content = "Create", IsDefault = true, MinWidth = 88 };
        accept.Classes.Add("primary");
        cancel.Click += (_, _) => dialog.Close((ArchiveCreationOptions?)null);
        choose.Click += async (_, _) =>
        {
            var folders = await dialog.StorageProvider.OpenFolderPickerAsync(
                new Avalonia.Platform.Storage.FolderPickerOpenOptions
                {
                    Title = "Choose archive folder",
                    AllowMultiple = false
                });
            var folder = folders.FirstOrDefault()?.Path.LocalPath;
            if (!string.IsNullOrWhiteSpace(folder))
                input.Text = Path.Combine(folder, Path.GetFileName(input.Text));
        };
        accept.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(input.Text)) return;
            var archiveFormat = format.SelectedIndex == 1 ? ArchiveFormat.Zip : ArchiveFormat.SevenZip;
            dialog.Close(new ArchiveCreationOptions(input.Text.Trim(), archiveFormat));
        };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Archive location", FontWeight = Avalonia.Media.FontWeight.SemiBold },
                input,
                format,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { choose, cancel, accept }
                }
            }
        };
        return await dialog.ShowDialog<ArchiveCreationOptions?>(_owner);
    }

    public async Task ShowArchiveAsync(string archivePath, IArchiveService archive)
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

        var password = new ArchivePassword((wasWrong, token) => PromptArchivePasswordAsync(archivePath, wasWrong, token));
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
            try { await RunArchiveAsync(title, action); }
            finally { actions.IsEnabled = true; }
        }

        async Task ExtractAsync(string[]? selected)
        {
            var destination = await PromptArchiveDestinationAsync(ArchiveFormats.WithoutExtension(archivePath));
            if (string.IsNullOrWhiteSpace(destination)) return;
            try
            {
                var message = string.Empty;
                await WorkAsync("Extracting archive", async (progress, token) =>
                    message = (await archive.ExtractAsync(archivePath, selected, destination, ResolveArchiveConflictsAsync, progress, token, password)).Message);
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
            if (!await ConfirmPermanentDeleteAsync(selected)) return;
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
        _archiveDialog = dialog;
        try { await dialog.ShowDialog(_owner); }
        finally { _archiveDialog = null; }
    }

    public async Task<TResult> ShowOperationProgressAsync<TResult>(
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

        dialog.Show(_archiveDialog ?? _owner);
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
}
