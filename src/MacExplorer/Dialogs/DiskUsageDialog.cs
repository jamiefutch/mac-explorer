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

/// <summary>Shows what takes up space in a folder.</summary>
internal static class DiskUsageDialog
{
    public static async Task<string?> ShowAsync(Window owner, string folder)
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
        return await dialog.ShowDialog<string?>(owner);
    }
}
