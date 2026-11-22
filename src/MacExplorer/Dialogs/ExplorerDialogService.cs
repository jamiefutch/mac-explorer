using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using MacExplorer.Services;

namespace MacExplorer.Dialogs;

public sealed class ExplorerDialogService : IExplorerDialogService
{
    private readonly Window _owner;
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
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 14,
            Children = { new TextBlock { Text = title }, input, error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { cancel, accept } } }
        };
        dialog.Opened += (_, _) =>
        {
            input.Focus();
            input.SelectionStart = 0;
            var extension = Path.GetExtension(initialName);
            input.SelectionEnd = title == "Rename" && extension.Length > 0 ? initialName.Length - extension.Length : initialName.Length;
        };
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

    public async Task ShowPropertiesAsync(string path)
    {
        var fullPath = Path.GetFullPath(path);
        FileSystemInfo item = Directory.Exists(fullPath)
            ? new DirectoryInfo(fullPath)
            : new FileInfo(fullPath);
        item.Refresh();
        if (!item.Exists) throw new FileNotFoundException("The selected item no longer exists.", fullPath);

        var rows = new List<(string Label, string Value)>
        {
            ("Name", item.Name),
            ("Type", item is DirectoryInfo ? "Folder" : string.IsNullOrEmpty(item.Extension) ? "File" : $"{item.Extension.TrimStart('.').ToUpperInvariant()} file"),
            ("Location", Path.GetDirectoryName(fullPath) ?? Path.GetPathRoot(fullPath) ?? fullPath),
            ("Size", item is FileInfo file ? FormatSize(file.Length) : "Not calculated for folders"),
            ("Created", item.CreationTime.ToString("g")),
            ("Modified", item.LastWriteTime.ToString("g")),
            ("Accessed", item.LastAccessTime.ToString("g")),
            ("Attributes", item.Attributes.ToString())
        };
        var dialog = Create("Properties");
        dialog.Width = 560;
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), RowSpacing = 8, ColumnSpacing = 12 };
        for (var index = 0; index < rows.Count; index++)
        {
            fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = rows[index].Label, FontWeight = Avalonia.Media.FontWeight.SemiBold };
            Grid.SetColumn(label, 0);
            Grid.SetRow(label, index);
            fields.Children.Add(label);
            var value = new TextBlock { Text = rows[index].Value, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            Grid.SetColumn(value, 1);
            Grid.SetRow(value, index);
            fields.Children.Add(value);
        }

        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 88 };
        close.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children =
            {
                new TextBlock { Text = fullPath, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.75 },
                fields,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { close } }
            }
        };
        await dialog.ShowDialog(_owner);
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
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 18,
            Children = { new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, close } };
        await dialog.ShowDialog(_owner);
    }

    public async Task<TResult> ShowOperationProgressAsync<TResult>(
        string title,
        Func<IProgress<PasteProgressEventArgs>, CancellationToken, Task<TResult>> workAsync)
    {
        var initialCaption = !string.IsNullOrWhiteSpace(title) ? title : "Copying items…";
        var dialog = Create(initialCaption);
        dialog.Width = 440;
        var cts = new CancellationTokenSource();
        var statusText = new TextBlock
        {
            Text = initialCaption,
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
        var currentOperation = title.StartsWith("Moving", StringComparison.OrdinalIgnoreCase) ? ClipboardOperation.Cut : ClipboardOperation.Copy;
        void DoCancel()
        {
            if (cancelled) return;
            cancelled = true;
            cancel.IsEnabled = false;
            cancel.Content = "Cancelling…";
            var opVerb = currentOperation == ClipboardOperation.Cut ? "move" : "copy";
            statusText.Text = $"Cancelling {opVerb}…";
            cts.Cancel();
        }

        cancel.Click += (_, _) => DoCancel();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; DoCancel(); }
        };
        dialog.Closing += (_, e) =>
        {
            if (!cts.IsCancellationRequested && !cancelled)
            {
                DoCancel();
            }
        };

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

        var progress = new Progress<PasteProgressEventArgs>(args =>
        {
            if (cancelled) return;
            currentOperation = args.Operation;
            var opName = args.Operation == ClipboardOperation.Cut ? "Moving" : "Copying";
            var fileName = Path.GetFileName(args.SourcePath);
            var caption = args.TotalCount == 1 ? $"{opName} “{fileName}”…" : $"{opName} {args.TotalCount} items…";
            statusText.Text = caption;
            dialog.Title = caption;
            currentFileText.Text = $"{opName} {fileName}";
            countText.Text = $"{args.CompletedCount} of {args.TotalCount}";
            progressBar.IsIndeterminate = false;
            progressBar.Maximum = Math.Max(1, args.TotalCount);
            progressBar.Value = args.CompletedCount;
        });

        dialog.Show(_owner);
        try
        {
            return await workAsync(progress, cts.Token);
        }
        finally
        {
            dialog.Close();
            cts.Dispose();
        }
    }
}
