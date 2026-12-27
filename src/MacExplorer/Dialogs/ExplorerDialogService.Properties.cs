using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MacExplorer.Controls;
using MacExplorer.Models;
using MacExplorer.Services;
using static MacExplorer.Dialogs.DialogWindow;

namespace MacExplorer.Dialogs;

public sealed partial class ExplorerDialogService
{
    private const string Pending = "…";

    public async Task ShowPropertiesAsync(IReadOnlyList<string> paths)
    {
        var items = paths.Select(Path.GetFullPath).ToArray();
        if (items.Length == 0) return;
        using var closed = new CancellationTokenSource();
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), RowSpacing = 8, ColumnSpacing = 12 };
        var texts = new List<SelectableTextBlock[]>();

        SelectableTextBlock AddRow(string label, string value)
        {
            var row = fields.RowDefinitions.Count;
            fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var name = new SelectableTextBlock { Text = label, FontWeight = Avalonia.Media.FontWeight.SemiBold };
            var text = new SelectableTextBlock { Text = value, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            Grid.SetRow(name, row);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            fields.Children.Add(name);
            fields.Children.Add(text);
            texts.Add([name, text]);
            return text;
        }

        var (title, load) = items.Length == 1
            ? DescribeItem(items[0], AddRow, closed.Token) : DescribeItems(items, AddRow, closed.Token);
        var header = new SelectableTextBlock { Text = title, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.75 };
        texts.Insert(0, [header]);
        var dialog = Create("Properties");
        dialog.Width = 560;
        TextSelectionGroup.Attach(dialog, texts.ToArray());
        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 88 };
        close.Click += (_, _) => dialog.Close();
        dialog.Closed += (_, _) => closed.Cancel();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children =
            {
                header,
                fields,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { close } }
            }
        };
        dialog.Opened += async (_, _) =>
        {
            try { await load(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Unable to read all properties"); }
        };
        await dialog.ShowDialog(_owner);
    }

    private static (string Title, Func<Task> Load) DescribeItem(string path, Func<string, string, SelectableTextBlock> addRow, CancellationToken token)
    {
        FileSystemInfo item = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        item.Refresh();
        if (!item.Exists) throw new FileNotFoundException("The selected item no longer exists.", path);
        var isLink = item.LinkTarget is not null;
        addRow("Name", item.Name);
        addRow("Type", (isLink ? "Link to " : string.Empty) + (item is DirectoryInfo folder
            ? MacPackages.IsPackage(folder) ? DirectoryItem.PackageType(folder.Extension) : isLink ? "folder" : "Folder"
            : string.IsNullOrEmpty(item.Extension) ? isLink ? "file" : "File" : $"{item.Extension.TrimStart('.').ToUpperInvariant()} file"));
        addRow("Location", Path.GetDirectoryName(path) ?? Path.GetPathRoot(path) ?? path);
        if (isLink) addRow("Link target", item.LinkTarget!);
        var measures = item is DirectoryInfo && !isLink;
        SelectableTextBlock? size = null;
        if (measures) size = addRow("Size", Pending);
        else if (item is FileInfo file && (!isLink || file.ResolveLinkTarget(true)?.Exists == true)) addRow("Size", ItemProperties.FormatSize(file.Length));
        addRow("Created", item.CreationTime.ToString("g"));
        addRow("Modified", item.LastWriteTime.ToString("g"));
        addRow("Accessed", item.LastAccessTime.ToString("g"));
        addRow("Hidden", item.Attributes.HasFlag(FileAttributes.Hidden) ? "Yes" : "No");
        var status = ItemProperties.ReadStatus(path);
        SelectableTextBlock? owner = null, group = null;
        if (OperatingSystem.IsWindows()) addRow("Attributes", item.Attributes.ToString());
        else addRow("Permissions", ItemProperties.FormatMode(status?.Mode ?? item.UnixFileMode));
        if (status is not null)
        {
            owner = addRow("Owner", Pending);
            group = addRow("Group", Pending);
        }
        return (path, async () =>
        {
            var measuring = measures ? MeasureAsync([path], size!, token) : Task.CompletedTask;
            if (status is { } found)
            {
                var names = await Task.Run(() => (ItemProperties.UserName(found.User), ItemProperties.GroupName(found.Group)), token);
                (owner!.Text, group!.Text) = names;
            }
            await measuring;
        });
    }

    private static (string Title, Func<Task> Load) DescribeItems(string[] paths, Func<string, string, SelectableTextBlock> addRow, CancellationToken token)
    {
        var count = addRow("Items", $"{paths.Length:N0}");
        var size = addRow("Size", Pending);
        var parents = paths.Select(Path.GetDirectoryName).Distinct(PathSafety.Comparer).Take(2).ToArray();
        addRow("Location", parents.Length == 1 ? parents[0] ?? paths[0] : "Several folders");
        return ($"{paths.Length:N0} items", async () =>
        {
            var result = await MeasureAsync(paths, size, token);
            count.Text = $"{paths.Length:N0} ({Count(result.Files, "file")}, {Count(result.Folders, "folder")})";
        });

        static string Count(int number, string name) => $"{number:N0} {name}{(number == 1 ? string.Empty : "s")}";
    }

    private static async Task<SelectionSize> MeasureAsync(string[] paths, SelectableTextBlock text, CancellationToken token)
    {
        var finished = false;
        var single = paths.Length == 1;
        string Format(FolderSize size) => single ? ItemProperties.FormatFolderSize(size with { Items = Math.Max(0, size.Items - 1) })
            : ItemProperties.FormatSize(size.Bytes);
        var progress = new Progress<SelectionSize>(value =>
        {
            if (!finished && !token.IsCancellationRequested) text.Text = $"{Format(value.Size)}{Pending}";
        });
        var result = await Task.Run(() => ItemProperties.Measure(paths, progress, token), token);
        finished = true;
        text.Text = string.Join('\n', new[] { Format(result.Size), ItemProperties.FormatUnreadable(result.Size) }.OfType<string>());
        return result;
    }
}
