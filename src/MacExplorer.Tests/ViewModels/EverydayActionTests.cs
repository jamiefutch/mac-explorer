using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class EverydayActionTests
{
    private sealed class Setup : IDisposable
    {
        public TemporaryDirectory Temp { get; } = new();
        public string Folder { get; }
        public Mock<IExplorerDialogService> Dialogs { get; } = new();
        public Mock<IExternalAppService> Apps { get; } = new();
        public MainWindowViewModel Vm { get; }
        public FileBrowserViewModel Browser => Vm.ActiveBrowser;
        public Setup()
        {
            Folder = Temp.Folder("files");
            var fileSystem = new TrashingFileSystem(Temp.Folder("trash"));
            var undo = new UndoRedoService(fileSystem);
            FileBrowserViewModel Create() => new(fileSystem, new ClipboardService(fileSystem), new SearchService(fileSystem), undo);
            var left = Create();
            Vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, Create(),
                dialogs: Dialogs.Object, browserFactory: Create, externalApps: Apps.Object);
        }
        public async Task Open(params string[] names)
        {
            foreach (var name in names)
                if (name.EndsWith('/')) Directory.CreateDirectory(Path.Combine(Folder, name)); else File.WriteAllText(Path.Combine(Folder, name), name);
            await Browser.NavigateToAsync(Folder);
        }
        public void Select(params string[] names) => Browser.SetSelectedItems(Browser.Files.Where(file => names.Contains(file.Name)));
        public string[] Names => Browser.Files.Select(file => file.Name).ToArray();
        public void Dispose() => Temp.Dispose();
    }

    [AvaloniaFact]
    public async Task FilterNarrowsThisFolderSurvivesRefreshAndClearsOnNavigation()
    {
        using var s = new Setup();
        await s.Open("Report.txt", "report2.txt", "photo.png", "sub/");
        File.WriteAllText(Path.Combine(s.Folder, "sub", "report3.txt"), "");
        s.Select("photo.png");
        s.Browser.IsFilterVisible = true;
        s.Browser.FilterText = "REPORT";
        Assert.Equal(new[] { "Report.txt", "report2.txt" }, s.Names.Order(StringComparer.Ordinal));
        // Hidden items must not stay selected, or Delete would act on something invisible.
        Assert.Empty(s.Browser.SelectedItems);

        await s.Browser.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, s.Browser.Files.Count);
        s.Browser.FilterText = "zzz";
        Assert.Contains("filter", s.Browser.EmptyStateMessage);

        await s.Browser.NavigateToAsync(Path.Combine(s.Folder, "sub"));
        Assert.False(s.Browser.IsFilterVisible);
        Assert.Equal(new[] { "report3.txt" }, s.Names);
    }

    [AvaloniaFact]
    public async Task ClosingTheFilterRestoresEverything()
    {
        using var s = new Setup();
        await s.Open("a", "b");
        s.Browser.IsFilterVisible = true;
        s.Browser.FilterText = "a";
        s.Browser.IsFilterVisible = false;
        Assert.Equal(2, s.Browser.Files.Count);
    }

    [AvaloniaFact]
    public async Task DuplicateAndNewFileCanBeUndone()
    {
        using var s = new Setup();
        await s.Open("a.txt", "b.txt");
        s.Select("a.txt", "b.txt");
        await s.Vm.DuplicateCommand.ExecuteAsync(null);
        Assert.Contains("a 1.txt", s.Names);
        Assert.Contains("b 1.txt", s.Names);
        await s.Browser.UndoCommand.ExecuteAsync(null);
        Assert.Equal(2, Directory.GetFiles(s.Folder).Length);

        s.Dialogs.Setup(x => x.EditNameAsync("New file", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Func<string, Task>>()))
            .Returns((string _, string _, string _, Func<string, Task> apply) => apply("new.md"));
        await s.Vm.NewFileCommand.ExecuteAsync(null);
        Assert.Equal("new.md", Assert.Single(s.Browser.SelectedItems).Name);
        await Assert.ThrowsAnyAsync<IOException>(() => s.Browser.CreateFileInAsync(s.Folder, "a.txt"));
        Assert.Equal("a.txt", File.ReadAllText(Path.Combine(s.Folder, "a.txt")));
        await s.Browser.UndoCommand.ExecuteAsync(null);
        Assert.False(File.Exists(Path.Combine(s.Folder, "new.md")));
    }

    [AvaloniaFact]
    public async Task RenamingSeveralItemsUsesTheBatchDialogAndSelectsTheResults()
    {
        using var s = new Setup();
        await s.Open("a.txt", "b.txt");
        s.Select("a.txt", "b.txt");
        s.Dialogs.Setup(x => x.BatchRenameAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<Func<IReadOnlyList<BatchRenameItem>, Task>>()))
            .Returns((IReadOnlyList<string> paths, Func<IReadOnlyList<BatchRenameItem>, Task> apply) =>
                apply(BatchRename.Plan(paths, new BatchRenameOptions(Prefix: "x-"))));
        await s.Vm.RenameCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "x-a.txt", "x-b.txt" }, s.Browser.SelectedItems.Select(item => item.Name).Order());
        await s.Browser.UndoCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "a.txt", "b.txt" }, s.Names.Order());
    }

    [AvaloniaFact]
    public async Task ExternalActionsFollowTheSelection()
    {
        using var s = new Setup();
        await s.Open("a.txt", "sub/");
        s.Vm.OpenTerminalCommand.Execute(null);
        s.Apps.Verify(x => x.OpenTerminal(s.Folder));
        s.Select("a.txt");
        Assert.False(s.Vm.OpenInNewTabCommand.CanExecute(null));
        s.Vm.RevealCommand.Execute(null);
        s.Apps.Verify(x => x.Reveal(Path.Combine(s.Folder, "a.txt")));

        s.Select("sub");
        s.Vm.OpenTerminalCommand.Execute(null);
        s.Apps.Verify(x => x.OpenTerminal(Path.Combine(s.Folder, "sub")));
        await s.Vm.OpenInNewTabCommand.ExecuteAsync(null);
        Assert.Equal(2, s.Vm.Tabs.Count);
        Assert.Equal(Path.Combine(s.Folder, "sub"), s.Vm.LeftBrowser.CurrentPath);
    }
}
