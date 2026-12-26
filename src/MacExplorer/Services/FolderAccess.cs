using System;
using System.Runtime.InteropServices;

namespace MacExplorer.Services;

/// <summary>Why a folder cannot be listed, in words for the user.</summary>
public sealed record AccessProblem(string Title, string Message, bool CanAllowInSettings);

public static class FolderAccess
{
    private const int OperationNotPermitted = 1;

    public static AccessProblem Describe(string path) => IsBlockedByPrivacy(path)
        ? new AccessProblem("Mac Explorer does not have access to this folder",
            "macOS protects this folder. To open it, allow Mac Explorer under Full Disk Access, then try again. You may have to quit and reopen Mac Explorer first.", true)
        : new AccessProblem("You do not have permission to open this folder",
            "Its owner or an administrator can change who may open it.", false);

    /// <summary>macOS reports a privacy block as EPERM, and ordinary permissions as EACCES. .NET does not tell them apart.</summary>
    private static bool IsBlockedByPrivacy(string path)
    {
        if (!OperatingSystem.IsMacOS()) return false;
        var folder = OpenDirectory(path);
        var error = Marshal.GetLastPInvokeError();
        if (folder == IntPtr.Zero) return error == OperationNotPermitted;
        _ = CloseDirectory(folder);
        return false;
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "opendir", SetLastError = true)]
    private static extern IntPtr OpenDirectory([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport("libSystem.B.dylib", EntryPoint = "closedir")]
    private static extern int CloseDirectory(IntPtr folder);
}
