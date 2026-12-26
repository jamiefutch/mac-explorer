using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using Xunit;
using Avalonia.Headless;

namespace MacExplorer.Tests.Views;

public sealed class TrashDialogTests
{
    [AvaloniaFact]
    public async System.Threading.Tasks.Task CancelIsTheDefaultWhenEmptyingTheTrash()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var answer = new ExplorerDialogService(owner).ConfirmEmptyTrashAsync(3);
            Dispatcher.UIThread.RunJobs();
            var dialog = owner.OwnedWindows.Single();
            var cancel = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button => button.IsDefault);
            Assert.Equal("Cancel", cancel.Content);
            Assert.True(cancel.IsFocused);
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(await answer);
        }
        finally { owner.Close(); }
    }
}
