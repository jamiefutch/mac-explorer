using MacExplorer.Models;
using Xunit;

namespace MacExplorer.Tests.Models;

public class FileSystemObjectTests
{
    [Fact]
    public void IsCut_PropertyChanged_Notifies()
    {
        var file = new FileItem("/tmp/test.txt");
        bool notified = false;
        file.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(FileSystemObject.IsCut)) notified = true; };
        file.IsCut = true;
        Assert.True(notified);
        Assert.True(file.IsCut);
    }
}
