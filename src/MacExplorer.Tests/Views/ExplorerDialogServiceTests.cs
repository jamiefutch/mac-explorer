using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using Xunit;

namespace MacExplorer.Tests.Views;

public class ExplorerDialogServiceTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../escape")]
    [InlineData("folder/name")]
    [InlineData("folder\\name")]
    public void NameValidationRejectsEmptyAndPathSegments(string name) =>
        Assert.Throws<ArgumentException>(() => ExplorerDialogService.ValidateName(name));

    [Fact]
    public void NameValidationAcceptsSingleNameWithSpacesAndExtension() =>
        ExplorerDialogService.ValidateName("Quarterly report.txt");

    [AvaloniaFact]
    public async Task PermanentDeleteDefaultsToCancelAndEnterNeverDeletes()
    {
        var owner = new Window();
        try
        {
            owner.Show();
            var pending = new ExplorerDialogService(owner).ConfirmPermanentDeleteAsync(new[] { "/example/item.txt" });
            var dialog = Assert.Single(owner.OwnedWindows);
            Dispatcher.UIThread.RunJobs();
            var buttons = dialog.GetVisualDescendants().OfType<Button>().ToArray();
            var cancel = Assert.Single(buttons, b => b.IsDefault);
            Assert.Equal("Cancel", cancel.Content);
            Assert.True(cancel.IsCancel);
            Assert.False(buttons.Single(b => Equals(b.Content, "Delete permanently")).IsDefault);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(pending.IsCompleted, "Enter must close the confirmation using its safe default.");
            Assert.False(await pending);
        }
        finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); }
    }

    [AvaloniaFact]
    public async Task EscapeCancelsNameDialogWithoutApplyingAndRenameSelectsStem()
    {
        var owner = new Window();
        var applied = false;
        try
        {
            owner.Show();
            var pending = new ExplorerDialogService(owner).EditNameAsync("Rename", "report.txt", "Rename",
                _ => { applied = true; return Task.CompletedTask; });
            var dialog = Assert.Single(owner.OwnedWindows);
            Dispatcher.UIThread.RunJobs();
            var input = Assert.Single(dialog.GetVisualDescendants().OfType<TextBox>());
            Assert.Equal(0, input.SelectionStart);
            Assert.Equal("report".Length, input.SelectionEnd);
            Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => b.IsDefault && Equals(b.Content, "Rename"));
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(pending.IsCompleted);
            await pending;
            Assert.False(applied);
        }
        finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); }
    }

    [AvaloniaFact]
    public async Task InvalidNameKeepsDialogOpenAndDoesNotCallMutation()
    {
        var owner = new Window();
        var applied = false;
        try
        {
            owner.Show();
            var pending = new ExplorerDialogService(owner).EditNameAsync("New folder", "New folder", "Create",
                _ => { applied = true; return Task.CompletedTask; });
            var dialog = Assert.Single(owner.OwnedWindows);
            Dispatcher.UIThread.RunJobs();
            var input = Assert.Single(dialog.GetVisualDescendants().OfType<TextBox>());
            input.Text = "../escape";
            var accept = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => b.IsDefault);
            accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(applied);
            Assert.False(pending.IsCompleted);
            Assert.True(dialog.IsVisible);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), text =>
                text.IsVisible && text.Text?.Contains("single file or folder name") == true);
            input.Text = "valid folder";
            accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(applied);
            Assert.True(pending.IsCompleted);
            await pending;
        }
        finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); }
    }

    [AvaloniaFact]
    public async Task OperationProgressDialogReportsProgressAndClosesOnComplete()
    {
        var owner = new Window();
        try
        {
            owner.Show();
            var service = new ExplorerDialogService(owner);
            var completedCount = 0;
            var inFlight = new TaskCompletionSource<bool>();

            var task = service.ShowOperationProgressAsync("Copying files", async (progress, token) =>
            {
                progress.Report(new MacExplorer.Services.ArchiveProgress(40, "Extracting file1.txt"));
                await inFlight.Task;
                progress.Report(new MacExplorer.Services.ArchiveProgress(80, "Extracting file2.txt"));
                completedCount = 2;
                return "done";
            });

            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(owner.OwnedWindows);
            Assert.True(dialog.IsVisible);

            var textBlocks = dialog.GetVisualDescendants().OfType<TextBlock>().ToArray();
            Assert.Contains(textBlocks, tb => tb.Text == "Copying files");
            Assert.Contains(textBlocks, tb => tb.Text == "Extracting file1.txt");
            Assert.Contains(textBlocks, tb => tb.Text == "40%");
            var bar = dialog.GetVisualDescendants().OfType<ProgressBar>().Single();
            Assert.False(bar.IsIndeterminate);
            Assert.Equal(40, bar.Value);
            Assert.DoesNotContain(textBlocks, tb => tb.Text?.Contains("Preparing") == true);

            var cancelBtn = dialog.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content?.ToString()?.Contains("Cancel") == true);
            Assert.NotNull(cancelBtn);

            inFlight.SetResult(true);
            var result = await task;
            Assert.Equal("done", result);
            Assert.Equal(2, completedCount);
        }
        finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); }
    }

    [AvaloniaFact]
    public async Task OperationProgressDialogInitialCaptionUsesProvidedTitleAndSingleItemCaption()
    {
        var owner = new Window();
        try
        {
            owner.Show();
            var service = new ExplorerDialogService(owner);
            var inFlight = new TaskCompletionSource<bool>();

            var task = service.ShowOperationProgressAsync("Copying “document.txt”…", async (progress, token) =>
            {
                Dispatcher.UIThread.RunJobs();
                await inFlight.Task;
                progress.Report(new MacExplorer.Services.ArchiveProgress(null, "Extracting document.txt"));
                return "done";
            });

            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(owner.OwnedWindows);
            var initialBlocks = dialog.GetVisualDescendants().OfType<TextBlock>().ToArray();
            Assert.Contains(initialBlocks, tb => tb.Text == "Copying “document.txt”…" && tb.FontWeight == Avalonia.Media.FontWeight.Medium);
            Assert.DoesNotContain(initialBlocks, tb => tb.Text?.Contains("Preparing") == true);

            inFlight.SetResult(true);
            var result = await task;
            Assert.Equal("done", result);
            Assert.Equal("Copying “document.txt”…", dialog.Title);
        }
        finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); }
    }

    [AvaloniaFact]
    public async Task OperationProgressDialogCancelAbortsTask()
    {
        var owner = new Window();
        try
        {
            owner.Show();
            var service = new ExplorerDialogService(owner);
            var wasCancelled = false;

            var task = service.ShowOperationProgressAsync("Copying files", async (progress, token) =>
            {
                try
                {
                    await Task.Delay(5000, token);
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                    throw;
                }
                return "completed";
            });

            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(owner.OwnedWindows);
            var cancelBtn = dialog.GetVisualDescendants().OfType<Button>().First(b => b.Content?.ToString()?.Contains("Cancel") == true);
            cancelBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            var textBlocks = dialog.GetVisualDescendants().OfType<TextBlock>().ToArray();
            Assert.Contains(textBlocks, tb => tb.Text == "Cancelling…");

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
            Assert.True(wasCancelled);
        }
        finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); }
    }
}
