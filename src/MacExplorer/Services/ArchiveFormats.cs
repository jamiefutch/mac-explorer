using System;
using System.Linq;

namespace MacExplorer.Services;

public static class ArchiveFormats
{
    private static readonly string[] Editable = [".7z", ".zip"];
    private static readonly string[] Supported = [".7z", ".zip", ".rar", ".tar", ".tar.gz", ".tgz"];

    public static bool IsSupported(string path) => HasExtension(path, Supported);

    public static bool CanEdit(string path) => HasExtension(path, Editable);

    private static bool HasExtension(string path, string[] extensions) =>
        extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
}
