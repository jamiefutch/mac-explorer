using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Xunit;

namespace MacExplorer.Tests.Views;

public class InlineRenameTests
{
    private sealed class Setup(TemporaryDirectory temp, FileBrowserViewModel browser, FolderPaneView pane, Window window)
    {
        public TemporaryDirectory Temp => temp;
        public FileBrowserViewModel Browser => browser;
        public FolderPaneView Pane => pane;
        public Window Window => window;
        public TextBox Box => pane.FindControl<TextBox>("RenameBox")!;
        public TextBlock Error => pane.FindControl<TextBlock>("RenameError")!;
        public bool IsEditing => pane.FindControl<Border>("RenameEditor")!.IsVisible;
        public bool Exists(string name) => File.Exists(Path.Combine(temp.Path, name));

        public async Task WaitAsync(Func<bool> condition)
        {
            for (var i = 0; i < 400 && !condition(); i++)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }
            Assert.True(condition());
        }

        public async Task RenameAsync(string name)
        {
            browser.SetSelectedItems([browser.Files.Single(file => file.Name == name)]);
            Dispatcher.UIThread.RunJobs();
            Assert.True(browser.InlineRename!(browser.SelectedFile!));
            await WaitAsync(() => IsEditing && Box.IsFocused);
        }

        public void Press(PhysicalKey key) => window.KeyPressQwerty(key, RawInputModifiers.None);

        public TextBlock Name(string name) => pane.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => block.Classes.Contains("itemName") && block.IsEffectivelyVisible && block.Text == name);

        public Point NamePoint(string name) => Name(name).TranslatePoint(new Point(Name(name).TextAlignment == TextAlignment.Center ? Name(name).Bounds.Width / 2 : 8, 6), window)!.Value;

        public void Click(string name)
        {
            var point = NamePoint(name);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task RunAsync(int view, Func<Setup, Task> test)
    {
        using var temp = new TemporaryDirectory();
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt" }) temp.File(name);
        var files = new FileSystemService();
        using var browser = new FileBrowserViewModel(files, new ExplorerFixture().Clipboard.Object, new SearchService(files), new UndoRedoService(files));
        await browser.NavigateToAsync(temp.Path);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = view, RenameClickDelay = TimeSpan.FromMilliseconds(40) };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await test(new Setup(temp, browser, pane, window));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public Task EnterRenamesAndKeepsTheItemSelected(int view) => RunAsync(view, async s =>
    {
        await s.RenameAsync("a.txt");
        Assert.Equal("a.txt", s.Box.Text);
        Assert.Equal("a", s.Box.SelectedText);
        Assert.Equal("New name for a.txt", AutomationProperties.GetName(s.Box));
        var box = s.Box.TranslatePoint(new Point(s.Box.Bounds.Width / 2, s.Box.Bounds.Height / 2), s.Window)!.Value;
        var name = s.Name("a.txt").TranslatePoint(new Point(0, s.Name("a.txt").Bounds.Height / 2), s.Window)!.Value;
        Assert.InRange(box.Y - name.Y, -10, 10);

        s.Box.Text = "z.txt";
        s.Press(PhysicalKey.Enter);
        await s.WaitAsync(() => !s.IsEditing && !s.Browser.IsBusy);

        Assert.True(s.Exists("z.txt"));
        Assert.False(s.Exists("a.txt"));
        Assert.Equal("z.txt", s.Browser.SelectedFile?.Name);
        s.Name("z.txt");
        await s.Browser.UndoCommand.ExecuteAsync(null);
        await s.WaitAsync(() => s.Exists("a.txt"));
    });

    [AvaloniaFact]
    public Task EscapeKeepsTheOldName() => RunAsync(0, async s =>
    {
        await s.RenameAsync("a.txt");
        s.Box.Text = "z.txt";
        s.Press(PhysicalKey.Escape);
        Dispatcher.UIThread.RunJobs();
        Assert.False(s.IsEditing);
        Assert.True(s.Exists("a.txt"));
        Assert.Equal("a.txt", s.Browser.SelectedFile?.Name);
    });

    [AvaloniaFact]
    public Task ClickingAnotherItemSavesAndSelectsIt() => RunAsync(0, async s =>
    {
        await s.RenameAsync("a.txt");
        s.Box.Text = "z.txt";
        s.Click("c.txt");
        await s.WaitAsync(() => !s.IsEditing && !s.Browser.IsBusy && s.Exists("z.txt"));
        Assert.Equal("c.txt", s.Browser.SelectedFile?.Name);
    });

    [AvaloniaFact]
    public Task ADuplicateNameKeepsTheEditorOpen() => RunAsync(0, async s =>
    {
        await s.RenameAsync("a.txt");
        s.Box.Text = "b.txt";
        s.Press(PhysicalKey.Enter);
        await s.WaitAsync(() => s.Error.IsVisible && !s.Browser.IsBusy);
        Assert.True(s.IsEditing);
        Assert.True(s.Box.IsFocused);
        Assert.False(string.IsNullOrWhiteSpace(s.Error.Text));
        Assert.True(s.Exists("a.txt"));
        s.Box.Text = "d.txt";
        s.Press(PhysicalKey.Enter);
        await s.WaitAsync(() => !s.IsEditing);
        Assert.True(s.Exists("d.txt"));
    });

    [AvaloniaFact]
    public Task ARefreshDoesNotEndEditing() => RunAsync(1, async s =>
    {
        await s.RenameAsync("b.txt");
        s.Box.Text = "typing";
        s.Temp.File("a0.txt");
        await s.Browser.RefreshAsync(TestContext.Current.CancellationToken);
        await s.WaitAsync(() => s.Browser.Files.Count == 4);
        Assert.True(s.IsEditing);
        Assert.Equal("typing", s.Box.Text);
        File.Delete(Path.Combine(s.Temp.Path, "b.txt"));
        await s.Browser.RefreshAsync(TestContext.Current.CancellationToken);
        await s.WaitAsync(() => !s.IsEditing);
    });

    [AvaloniaFact]
    public Task TabContinuesWithTheNextItem() => RunAsync(1, async s =>
    {
        await s.RenameAsync("a.txt");
        s.Box.Text = "z.txt";
        s.Press(PhysicalKey.Tab);
        await s.WaitAsync(() => s.IsEditing && s.Box.Text == "b.txt" && s.Box.IsFocused);
        Assert.Equal("b.txt", s.Browser.SelectedFile?.Name);
        Assert.True(s.Exists("z.txt"));
    });

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public Task ASlowSecondClickOnTheNameStartsRenamingButADoubleClickOpens(int view) => RunAsync(view, async s =>
    {
        var opened = 0;
        s.Pane.OpenRequested += (_, _) => opened++;
        s.Click("a.txt");
        await Task.Delay(120, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        Assert.False(s.IsEditing);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        s.Click("a.txt");
        s.Click("a.txt");
        await Task.Delay(120, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, opened);
        Assert.False(s.IsEditing);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        s.Click("a.txt");
        await s.WaitAsync(() => s.IsEditing);
    });
}
