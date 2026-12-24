using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class ExternalAppServiceTests
{
    [Fact]
    public void MacCommandsPassPathsAsSeparateArguments()
    {
        const string path = "/tmp/-a \"b\"; c";
        Assert.Equal(new[] { "-R", path }, ExternalAppService.RevealCommand(HostPlatform.MacOS, path).Arguments);
        Assert.Equal(new[] { "-a", "Terminal", path }, ExternalAppService.TerminalCommand(HostPlatform.MacOS, path).Arguments);
        Assert.Equal(new[] { "-a", "/Applications/X.app", path },
            ExternalAppService.OpenWithCommand(HostPlatform.MacOS, path, "/Applications/X.app").Arguments);
        Assert.Throws<ArgumentException>(() => ExternalAppService.OpenWithCommand(HostPlatform.MacOS, path, null));
    }

    [Fact]
    public void WindowsTerminalUsesTheFolderAsItsWorkingDirectoryNotAsCommandText()
    {
        var command = ExternalAppService.TerminalCommand(HostPlatform.Windows, @"C:\a & b");
        Assert.Equal(@"C:\a & b", command.WorkingDirectory);
        Assert.DoesNotContain(command.Arguments, argument => argument.Contains('&'));
    }
}
