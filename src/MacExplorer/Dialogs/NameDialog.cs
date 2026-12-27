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

/// <summary>Asks for one file or folder name and stays open until the change succeeds.</summary>
internal static class NameDialog
{
    public static async Task EditNameAsync(Window owner, string title, string initialName, string acceptLabel, Func<string, Task> apply)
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
        await dialog.ShowDialog(owner);
    }

    public static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || Path.IsPathRooted(name)
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains('/') || name.Contains('\\'))
            throw new ArgumentException("Enter a single file or folder name, without path separators.");
    }
}
