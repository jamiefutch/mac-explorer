using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MacExplorer.Services;

internal static class FolderMetadata
{
    public const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode SetIdBits = UnixFileMode.SetUser | UnixFileMode.SetGroup;
    private const uint ExtendedAttributesNoFollow = (1u << 2) | (1u << 18) | (1u << 19);
    private const uint FileMetadata = 1u | (1u << 1) | (1u << 2);
    private const int NotPermitted = 1;
    private const int TooLarge = 7;
    private const int AccessDenied = 13;
    private const int InvalidArgument = 22;
    private const int OutOfRange = 34;
    private const int NotSupported = 45;
    private const int NotImplemented = 78;
    private const int AttributeNotFound = 93;
    private const int OperationNotSupported = 102;

    public static void CreateOwnerOnly(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, OwnerOnly);
    }

    public static void Copy(string source, string destination, Func<string, string, int> copyAttributes)
    {
        var original = new DirectoryInfo(source);
        if (!original.Exists) throw new DirectoryNotFoundException(source);
        if (!Directory.Exists(destination)) throw new DirectoryNotFoundException(destination);
        Attempt(destination, () =>
        {
            var error = copyAttributes(source, destination);
            if (error != 0) throw new IOException($"Unable to copy the attributes of {source}: {Marshal.GetPInvokeErrorMessage(error)}", error);
        });
        Attempt(destination, () => Directory.SetCreationTimeUtc(destination, original.CreationTimeUtc));
        Attempt(destination, () => Directory.SetLastWriteTimeUtc(destination, original.LastWriteTimeUtc));
        Attempt(destination, () =>
        {
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(destination, original.UnixFileMode & ~SetIdBits);
        });
    }

    public static void CopyFile(string source, string destination)
    {
        var original = new FileInfo(source);
        Attempt(destination, () =>
        {
            if (OperatingSystem.IsMacOS())
            {
                if (CopyFile(source, destination, IntPtr.Zero, FileMetadata) == 0) return;
                var error = Marshal.GetLastPInvokeError();
                throw new IOException($"Unable to copy the attributes of {source}: {Marshal.GetPInvokeErrorMessage(error)}", error);
            }
            File.SetLastWriteTimeUtc(destination, original.LastWriteTimeUtc);
            if (OperatingSystem.IsWindows()) File.SetAttributes(destination, original.Attributes);
            else File.SetUnixFileMode(destination, original.UnixFileMode & ~SetIdBits);
        });
    }

    public static int CopyAttributes(string source, string destination) =>
        !OperatingSystem.IsMacOS() || CopyFile(source, destination, IntPtr.Zero, ExtendedAttributesNoFollow) == 0
            ? 0 : Marshal.GetLastPInvokeError();

    private static void Attempt(string destination, Action copy)
    {
        try { copy(); }
        catch (Exception ex) when (ex is UnauthorizedAccessException || (ex is IOException && IsTolerated(ex.HResult)))
        {
            Serilog.Log.Debug(ex, "Some folder metadata was not copied to {Destination}", destination);
        }
    }

    private static bool IsTolerated(int error) => error is NotPermitted or TooLarge or AccessDenied or InvalidArgument
        or OutOfRange or NotSupported or NotImplemented or AttributeNotFound or OperationNotSupported;

    [DllImport("libSystem.B.dylib", EntryPoint = "copyfile", SetLastError = true)]
    private static extern int CopyFile(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string from,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string to,
        IntPtr state,
        uint flags);
}
