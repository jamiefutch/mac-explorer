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

/// <summary>Asks what to do with items that already exist.</summary>
internal static class ConflictDialog
{
    public static async Task<PasteConflictDecision?> ResolveAsync(Window owner, PasteConflict conflict, CancellationToken cancellationToken)
    {
        var applyToAll = new CheckBox { Content = "Apply to all remaining conflicts", IsVisible = conflict.RemainingCount > 1 };
        var action = await AskAsync(owner, "Item already exists",
            $"“{Path.GetFileName(conflict.DestinationPath)}” already exists in "
                + $"“{Path.GetFileName(Path.GetDirectoryName(conflict.DestinationPath))}”.\n\nReplace moves the existing item to Trash.",
            applyToAll, cancellationToken);
        return new PasteConflictDecision(action, action != PasteConflictAction.Cancel && applyToAll.IsChecked == true);
    }

    public static Task<PasteConflictAction> ResolveArchiveAsync(Window owner, IReadOnlyList<string> existing, CancellationToken cancellationToken)
    {
        var names = string.Join('\n', existing.Take(5)) + (existing.Count > 5 ? $"\nand {existing.Count - 5} more" : string.Empty);
        return AskAsync(owner, existing.Count == 1 ? "File already exists" : "Files already exist",
            $"{(existing.Count == 1 ? "1 file already exists" : $"{existing.Count} files already exist")} in the destination:\n\n{names}"
                + "\n\nReplace overwrites the existing files. They are not moved to Trash.",
            null, cancellationToken);
    }

    private static async Task<PasteConflictAction> AskAsync(Window owner, string title, string message, CheckBox? option, CancellationToken cancellationToken)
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
        return await dialog.ShowDialog<PasteConflictAction?>(owner) ?? PasteConflictAction.Cancel;
    }
}
