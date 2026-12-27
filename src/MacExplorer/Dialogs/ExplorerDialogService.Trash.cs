using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static MacExplorer.Dialogs.DialogWindow;

namespace MacExplorer.Dialogs;

public sealed partial class ExplorerDialogService
{
    public async Task<bool> ConfirmEmptyTrashAsync(int count)
    {
        var dialog = Create("Empty Trash?");
        var cancel = new Button { Content = "Cancel", IsCancel = true, IsDefault = true, MinWidth = 88 };
        var empty = new Button { Content = "Empty Trash", MinWidth = 120 };
        empty.Classes.Add("danger");
        cancel.Click += (_, _) => dialog.Close(false);
        empty.Click += (_, _) => dialog.Close(true);
        dialog.Content = Message(count == 1 ? "Permanently delete the item in the Trash?\n\nThis action cannot be undone."
            : $"Permanently delete the {count} items in the Trash?\n\nThis action cannot be undone.", cancel, empty);
        dialog.Opened += (_, _) => cancel.Focus();
        return await dialog.ShowDialog<bool>(_owner);
    }

    private static StackPanel Message(string text, params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        row.Children.AddRange(buttons);
        return new StackPanel
        {
            Margin = new Thickness(20), Spacing = 18,
            Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, row }
        };
    }
}
