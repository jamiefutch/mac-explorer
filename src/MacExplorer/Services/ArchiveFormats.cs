using System;
using System.Linq;

namespace MacExplorer.Services;

public static class ArchiveFormats
{
    private static readonly string[] Editable = [".7z", ".zip"];
    private static readonly string[] CompressedTar = [".tar.gz", ".tgz"];
    private static readonly string[] Supported = [.. Editable, ".rar", ".tar", .. CompressedTar];

    public static bool IsSupported(string path) => HasExtension(path, Supported);

    public static bool CanEdit(string path) => HasExtension(path, Editable);

    public static bool IsZip(string path) => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    public static bool IsCompressedTar(string path) => HasExtension(path, CompressedTar);

    public static string WithoutExtension(string path)
    {
        var extension = Supported.Where(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)).MaxBy(extension => extension.Length);
        return extension is null ? path : path[..^extension.Length];
    }

    private static bool HasExtension(string path, string[] extensions) =>
        extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
}
