using System;
using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using MacExplorer.Converters;
using MacExplorer.Models;
using Xunit;

namespace MacExplorer.Tests.Views;

public class ExplorerIconResourcesTests
{
    private static readonly string[] RequiredIconKeys =
    {
        "IconFolder",
        "IconFile",
        "IconDocuments",
        "IconBack",
        "IconForward",
        "IconUp",
        "IconRefresh",
        "IconSearch",
        "IconNewFolder",
        "IconCopy",
        "IconCut",
        "IconPaste",
        "IconUndo",
        "IconRedo",
        "IconRename",
        "IconDelete",
        "IconDualPane",
        "IconHome",
        "IconDesktop",
        "IconDownload",
        "IconPicture",
        "IconMusic",
        "IconVideo",
        "IconCloud",
        "IconCancel",
        "IconMessage",
        "IconTheme",
        "IconDotFiles",
        "IconNewTab",
        "IconLive"
    };

    [AvaloniaFact]
    public void AllIconResourcesParseToNonEmptyGeometry()
    {
        var dictionary = new ResourceInclude(new Uri("avares://MacExplorer/"))
        {
            Source = new Uri("avares://MacExplorer/Styles/ExplorerResources.axaml")
        };

        foreach (var key in RequiredIconKeys)
        {
            Assert.True(dictionary.TryGetResource(key, null, out var resource), $"Missing icon resource: {key}");
            var geometry = Assert.IsAssignableFrom<Geometry>(resource);
            Assert.True(geometry.Bounds.Width > 0, $"Icon {key} has zero width");
            Assert.True(geometry.Bounds.Height > 0, $"Icon {key} has zero height");
        }
    }

    [AvaloniaTheory]
    [InlineData("Home")]
    [InlineData("Desktop")]
    [InlineData("Downloads")]
    [InlineData("Documents")]
    [InlineData("Pictures")]
    [InlineData("Music")]
    [InlineData("Movies")]
    [InlineData("iCloud Drive")]
    public void ConverterResolvesSidebarIcons(string label)
    {
        var converter = new ExplorerIconConverter();
        var result = converter.Convert(label, typeof(Geometry), null, CultureInfo.InvariantCulture);
        Assert.IsAssignableFrom<Geometry>(result);
    }

    [AvaloniaFact]
    public void ConverterResolvesFolderFileAndDistinctDocumentsIcon()
    {
        var converter = new ExplorerIconConverter();
        var now = DateTime.UtcNow;
        var folder = new DirectoryItem("Folder", "/tmp/Folder", now, now, now, System.IO.FileAttributes.Directory);
        var file = new FileItem("note.txt", "/tmp/note.txt", 12, "Text", now, now, now, System.IO.FileAttributes.Normal);
        var folderIcon = Assert.IsAssignableFrom<Geometry>(converter.Convert(folder, typeof(Geometry), null, CultureInfo.InvariantCulture));
        var fileIcon = Assert.IsAssignableFrom<Geometry>(converter.Convert(file, typeof(Geometry), null, CultureInfo.InvariantCulture));
        var docsIcon = Assert.IsAssignableFrom<Geometry>(converter.Convert("Documents", typeof(Geometry), null, CultureInfo.InvariantCulture));

        Assert.True(folderIcon.Bounds.Width > 0);
        Assert.True(fileIcon.Bounds.Width > 0);
        Assert.NotSame(fileIcon, docsIcon);
    }
}
