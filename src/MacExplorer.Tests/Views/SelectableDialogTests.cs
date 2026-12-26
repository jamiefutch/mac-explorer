using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using Xunit;

namespace MacExplorer.Tests.Views;

public class SelectableDialogTests
{
    private static readonly string[] ExtraLabels = OperatingSystem.IsWindows() ? ["Attributes"]
        : OperatingSystem.IsMacOS() ? ["Permissions", "Owner", "Group"] : ["Permissions"];
    private static readonly string[] Labels = ["Name", "Type", "Location", "Size", "Created", "Modified", "Accessed", "Hidden", .. ExtraLabels];

    private static async Task RunAsync(Func<ExplorerDialogService, Task> show, Func<Window, SelectableTextBlock[], Task> test)
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var open = show(new ExplorerDialogService(owner));
            Dispatcher.UIThread.RunJobs();
            var dialog = owner.OwnedWindows.Single();
            dialog.UpdateLayout();
            await dialog.Clipboard!.SetTextAsync("untouched");
            await test(dialog, dialog.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray());
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(open.IsCompleted);
            await open;
        }
        finally { owner.Close(); }
    }

    private static Task PropertiesAsync(Func<Window, SelectableTextBlock[], string, Task> test)
    {
        var temp = new TemporaryDirectory();
        var file = temp.File("some report.txt", "hello");
        return RunAsync(service => service.ShowPropertiesAsync([file]), async (dialog, blocks) =>
        {
            try { await test(dialog, blocks, file); }
            finally { temp.Dispose(); }
        });
    }

    private static void Press(Window dialog, bool copy)
    {
        var keys = Application.Current!.PlatformSettings!.HotkeyConfiguration;
        var gesture = (copy ? keys.Copy : keys.SelectAll).First();
        var modifiers = gesture.KeyModifiers.HasFlag(KeyModifiers.Meta) ? RawInputModifiers.Meta : RawInputModifiers.Control;
        dialog.KeyPressQwerty(copy ? PhysicalKey.C : PhysicalKey.A, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static Point At(Window dialog, SelectableTextBlock block, int index)
    {
        var bounds = block.TextLayout.HitTestTextPosition(index);
        return block.TranslatePoint(new Point(bounds.X + 0.5, bounds.Y + bounds.Height / 2), dialog)!.Value;
    }

    private static void Drag(Window dialog, Point from, Point to)
    {
        dialog.MouseDown(from, MouseButton.Left);
        dialog.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2), RawInputModifiers.LeftMouseButton);
        dialog.MouseMove(to, RawInputModifiers.LeftMouseButton);
        dialog.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public Task SelectAllCopiesEveryRow() => PropertiesAsync(async (dialog, blocks, file) =>
    {
        Press(dialog, copy: false);
        Press(dialog, copy: true);
        var lines = (await dialog.Clipboard!.TryGetTextAsync())!.Split(Environment.NewLine);
        Assert.Equal(1 + 2 * Labels.Length, blocks.Length);
        Assert.Equal(file, lines[0]);
        Assert.Equal(Labels, lines.Skip(1).Select(line => line.Split('\t')[0]));
        Assert.Contains("Name\tsome report.txt", lines);
        Assert.Contains("Size\t5 bytes", lines);
    });

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PartOfOneValueIsCopiedAlone(bool withMenu) => PropertiesAsync(async (dialog, blocks, _) =>
    {
        var name = blocks.Single(block => block.Text == "some report.txt");
        Drag(dialog, At(dialog, name, 5), At(dialog, name, 11));
        if (withMenu) name.Copy();
        else Press(dialog, copy: true);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("report", await dialog.Clipboard!.TryGetTextAsync());
    });

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ASelectionCanSpanRows(bool upwards) => PropertiesAsync(async (dialog, blocks, _) =>
    {
        var start = At(dialog, blocks.Single(block => block.Text == "some report.txt"), 5);
        var end = At(dialog, blocks.Single(block => block.Text == "TXT file"), 3);
        Drag(dialog, upwards ? end : start, upwards ? start : end);
        Press(dialog, copy: true);
        Assert.Equal($"report.txt{Environment.NewLine}Type\tTXT", await dialog.Clipboard!.TryGetTextAsync());

        var size = blocks.Single(block => block.Text == "5 bytes");
        Drag(dialog, At(dialog, size, 0), At(dialog, size, 1));
        Press(dialog, copy: true);
        Assert.Equal("5", await dialog.Clipboard!.TryGetTextAsync());
    });

    [AvaloniaFact]
    public Task CopyWithNothingSelectedLeavesTheClipboardAlone() => PropertiesAsync(async (dialog, blocks, _) =>
    {
        Press(dialog, copy: true);
        Assert.Equal("untouched", await dialog.Clipboard!.TryGetTextAsync());
        Assert.All(blocks, block => Assert.False(KeyboardNavigation.GetIsTabStop(block)));
    });

    [AvaloniaFact]
    public Task MessagesCanBeSelectedToo() => RunAsync(service => service.ShowMessageAsync("Operation failed", "Could not open the file."), async (dialog, blocks) =>
    {
        var message = Assert.Single(blocks);
        Drag(dialog, At(dialog, message, 6), At(dialog, message, 10));
        Press(dialog, copy: true);
        Assert.Equal("not ", await dialog.Clipboard!.TryGetTextAsync());
        Press(dialog, copy: false);
        Press(dialog, copy: true);
        Assert.Equal("Could not open the file.", await dialog.Clipboard!.TryGetTextAsync());
    });
}
