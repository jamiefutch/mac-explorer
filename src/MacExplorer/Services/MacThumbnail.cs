using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>Asks macOS for a still image of a file, such as the first page of a PDF or a frame of a video.</summary>
internal static class MacThumbnail
{
    private const nuint ThumbnailOnly = 4;
    private const string SaveSelector = "saveBestRepresentationForRequest:toFileAtURL:withContentType:completionHandler:";
    private static readonly unsafe BlockDescriptor* Descriptor = CreateDescriptor();

    /// <summary>The path of a PNG that the caller deletes, or null when macOS has no image for this type.</summary>
    public static async Task<string?> CreateAsync(string path, int side, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsMacOS() || !ObjectiveC.Load("QuickLookThumbnailing")) return null;
        var target = Path.Combine(Path.GetTempPath(), $"MacExplorer-preview-{Guid.NewGuid():N}.png");
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (generator, request) = Start(path, target, side, finished);
        if (request == IntPtr.Zero) return null;
        try
        {
            using var registration = cancellationToken.Register(() => ObjectiveC.Send(generator, "cancelRequest:", request));
            if (await finished.Task && !cancellationToken.IsCancellationRequested) return target;
        }
        finally { ObjectiveC.Send(request, "release"); }
        File.Delete(target);
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    private static unsafe (IntPtr Generator, IntPtr Request) Start(string path, string target, int side, TaskCompletionSource<bool> finished) => ObjectiveC.InPool(() =>
    {
        var generator = ObjectiveC.Send(ObjectiveC.GetClass("QLThumbnailGenerator"), "sharedGenerator");
        if (generator == IntPtr.Zero || !ObjectiveC.RespondsTo(generator, SaveSelector)) return default;
        var request = ObjectiveC.SendThumbnailRequest(ObjectiveC.Send(ObjectiveC.GetClass("QLThumbnailGenerationRequest"), "alloc"),
            ObjectiveC.FileUrl(path), side, 1, ThumbnailOnly);
        if (request == IntPtr.Zero) return default;
        var block = new Block
        {
            Class = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteStackBlock"),
            Invoke = &Finished,
            Descriptor = Descriptor,
            Context = GCHandle.ToIntPtr(GCHandle.Alloc(finished))
        };
        ObjectiveC.Send(generator, SaveSelector, request, ObjectiveC.FileUrl(target), ObjectiveC.Text("public.png"), (IntPtr)(&block));
        return (generator, request);
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void Finished(Block* block, IntPtr error)
    {
        var handle = GCHandle.FromIntPtr(block->Context);
        ((TaskCompletionSource<bool>)handle.Target!).TrySetResult(error == IntPtr.Zero);
        handle.Free();
    }

    private static unsafe BlockDescriptor* CreateDescriptor()
    {
        var descriptor = (BlockDescriptor*)NativeMemory.Alloc((nuint)sizeof(BlockDescriptor));
        *descriptor = new BlockDescriptor { Size = (nuint)sizeof(Block) };
        return descriptor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Block
    {
        public IntPtr Class;
        public int Flags;
        public int Reserved;
        public delegate* unmanaged[Cdecl]<Block*, IntPtr, void> Invoke;
        public BlockDescriptor* Descriptor;
        public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockDescriptor
    {
        public nuint Reserved;
        public nuint Size;
    }
}
