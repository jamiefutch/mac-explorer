using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.Views;
using Xunit;

namespace MacExplorer.Tests.Views;

public class TypeAheadTests
{
    private sealed class FakeClock : TimeProvider
    {
        private long _now = 1;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _now;
        public void Advance(int milliseconds) => _now += milliseconds;
    }

    private static readonly string[] Names = ["_notes", "apple", "archive", "Éclair", "my file", "myth", "owl", "pear", "Proposal.pdf", "rose", "日本"];

    [Fact]
    public void LettersFormAPrefixUntilAPause()
    {
        var clock = new FakeClock();
        var search = new TypeAhead(clock);
        Assert.Equal(7, search.Find("p", Names, -1));
        clock.Advance(900);
        Assert.Equal(8, search.Find("r", Names, 7));
        clock.Advance(900);
        Assert.Equal(8, search.Find("o", Names, 8));
        clock.Advance(1000);
        Assert.False(search.IsActive);
        Assert.Equal(9, search.Find("r", Names, 8));
    }

    [Fact]
    public void OneLetterStepsThroughItsMatches()
    {
        var search = new TypeAhead(new FakeClock());
        Assert.Equal(1, search.Find("a", Names, -1));
        Assert.Equal(2, search.Find("a", Names, 1));
        Assert.Equal(1, search.Find("A", Names, 2));
    }

    [Theory]
    [InlineData("é", 3)]
    [InlineData("e", 3)]
    [InlineData("_", 0)]
    [InlineData("日", 10)]
    [InlineData("x", -1)]
    public void AnyCharacterCanBeTyped(string text, int expected) =>
        Assert.Equal(expected, new TypeAhead(new FakeClock()).Find(text, Names, -1));

    [Fact]
    public void AnEmptyFolderHasNoMatch() => Assert.Equal(-1, new TypeAhead(new FakeClock()).Find("a", [], -1));

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TypingSelectsTheNameInEveryView(int viewMode)
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        f.Listings[f.Root] = Names.Select(name => (FileSystemObject)f.File(name)).ToArray();
        await browser.NavigateToAsync(f.Root);
        var clock = new FakeClock();
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = viewMode, TypeAheadClock = clock };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(pane.FindControl<Control>(viewMode switch { 0 => "Details", 1 => "List", _ => "Icons" })!.Focus());

            Type(window, PhysicalKey.P, "p");
            Type(window, PhysicalKey.R, "r");
            Type(window, PhysicalKey.O, "o");
            Assert.Equal("Proposal.pdf", browser.SelectedFile?.Name);

            clock.Advance(2000);
            Type(window, PhysicalKey.M, "m");
            Type(window, PhysicalKey.Y, "y");
            Type(window, PhysicalKey.Space, " ");
            Type(window, PhysicalKey.F, "f");
            Assert.Equal("my file", browser.SelectedFile?.Name);

            clock.Advance(2000);
            Type(window, PhysicalKey.Space, " ");
            Assert.Null(browser.SelectedFile);

            Type(window, PhysicalKey.A, "a");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Type(window, PhysicalKey.R, "r");
            Assert.Equal("rose", browser.SelectedFile?.Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task TypingInTheFilterDoesNotMoveTheSelection()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        f.Listings[f.Root] = Names.Select(name => (FileSystemObject)f.File(name)).ToArray();
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser };
        var box = new TextBox();
        var window = new Window { Width = 900, Height = 500, Content = new DockPanel { Children = { box, pane } } };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            box.Focus();
            Type(window, PhysicalKey.P, "p");
            Assert.Equal("p", box.Text);
            Assert.Null(browser.SelectedFile);
        }
        finally { window.Close(); }
    }

    internal static void Type(Window window, PhysicalKey key, string text)
    {
        var handled = false;
        void Watch(object? sender, KeyEventArgs e) => handled |= e.Handled;
        window.AddHandler(InputElement.KeyDownEvent, Watch, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.RemoveHandler(InputElement.KeyDownEvent, Watch);
        if (!handled) window.KeyTextInput(text);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
