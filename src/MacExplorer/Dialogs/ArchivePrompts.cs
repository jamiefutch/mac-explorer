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

/// <summary>Small questions before an archive is created, opened or extracted.</summary>
internal static class ArchivePrompts
{
    public static async Task<string?> AskDestinationAsync(Window owner, string initialPath)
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
        return await dialog.ShowDialog<string?>(owner);
    }

    public static async Task<string?> AskPasswordAsync(Window owner, string archivePath, bool wasWrong, CancellationToken cancellationToken)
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
        return await dialog.ShowDialog<string?>(owner);
    }

    public static async Task<ArchiveCreationOptions?> AskCreationAsync(Window owner, string initialName, bool zipOnly)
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
        return await dialog.ShowDialog<ArchiveCreationOptions?>(owner);
    }
}
