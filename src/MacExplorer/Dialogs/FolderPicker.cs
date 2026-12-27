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

/// <summary>Jumps to a recent or favorite folder by typing part of its name.</summary>
internal static class FolderPicker
{
    /// <summary>Folder-name matches first, then matches anywhere in the path; each keeps the most recent first.</summary>
    internal static IReadOnlyList<string> MatchFolders(IReadOnlyList<string> folders, string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Matches(string value) => words.All(word => value.Contains(word, StringComparison.CurrentCultureIgnoreCase));
        return folders.Where(Matches).OrderBy(path => Matches(Path.GetFileName(path)) ? 0 : 1).ToArray();
    }

    public static async Task<string?> PickFolderAsync(Window owner, IReadOnlyList<string> folders, Action clearRecent)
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
        return await dialog.ShowDialog<string?>(owner);
    }
}
