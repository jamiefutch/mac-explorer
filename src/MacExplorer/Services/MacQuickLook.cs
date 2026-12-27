using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MacExplorer.Services;

/// <summary>Drives QLPreviewPanel. All calls come from the main thread, which AppKit requires.</summary>
public sealed unsafe class MacQuickLook : IQuickLook
{
    private const nint KeyDown = 10;
    private const int FirstArrowKey = 123;
    private const int LastArrowKey = 126;
    private static MacQuickLook? _current;
    private static IntPtr _source;
    private IntPtr[] _urls = [];
    private Action<QuickLookKey>? _onKey;

    public object? Owner { get; private set; }
    public bool IsOpen => _source != IntPtr.Zero && ObjectiveC.InPool(() =>
        ObjectiveC.Is(ObjectiveC.GetClass("QLPreviewPanel"), "sharedPreviewPanelExists") && ObjectiveC.Is(Panel, "isVisible"));

    private static IntPtr Panel => ObjectiveC.Send(ObjectiveC.GetClass("QLPreviewPanel"), "sharedPreviewPanel");

    public void Show(object owner, IReadOnlyList<string> paths, Action<QuickLookKey> onKey)
    {
        if (paths.Count == 0 || !Prepare()) return;
        (Owner, _onKey) = (owner, onKey);
        ObjectiveC.InPool(() =>
        {
            var previous = _urls;
            _urls = paths.Select(path => ObjectiveC.Send(ObjectiveC.FileUrl(path), "retain")).ToArray();
            _current = this;
            var panel = Panel;
            if (ObjectiveC.Is(panel, "isVisible")) ObjectiveC.Send(panel, "reloadData");
            else
            {
                ObjectiveC.Send(panel, "makeKeyAndOrderFront:", IntPtr.Zero);
                ObjectiveC.Send(panel, "updateController");
            }
            foreach (var url in previous) ObjectiveC.Send(url, "release");
            return true;
        });
    }

    public void Close()
    {
        (Owner, _onKey) = (null, null);
        if (IsOpen) ObjectiveC.InPool(() => ObjectiveC.Send(Panel, "orderOut:", IntPtr.Zero));
    }

    /// <summary>The panel asks the responders of the active window who controls it, and the application is the last one.</summary>
    private static bool Prepare()
    {
        if (_source != IntPtr.Zero) return true;
        if (!ObjectiveC.Load("AppKit") || !ObjectiveC.Load("Quartz")) return false;
        var type = ObjectiveC.CreateClass(ObjectiveC.GetClass("NSObject"), "MacExplorerQuickLookSource", 0);
        if (type == IntPtr.Zero) return false;
        Add(type, "numberOfPreviewItemsInPreviewPanel:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, nint>)&Count, "q@:@");
        Add(type, "previewPanel:previewItemAtIndex:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, nint, IntPtr>)&Item, "@@:@q");
        Add(type, "previewPanel:handleEvent:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, byte>)&HandleEvent, "c@:@@");
        ObjectiveC.RegisterClass(type);
        var application = ObjectiveC.GetClass("NSApplication");
        Add(application, "acceptsPreviewPanelControl:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, byte>)&Accept, "c@:@");
        Add(application, "beginPreviewPanelControl:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)&Begin, "v@:@");
        Add(application, "endPreviewPanelControl:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)&End, "v@:@");
        _source = ObjectiveC.Send(ObjectiveC.Send(type, "alloc"), "init");
        return _source != IntPtr.Zero;
    }

    private static void Add(IntPtr type, string selector, IntPtr method, string signature) =>
        ObjectiveC.AddMethod(type, ObjectiveC.GetSelector(selector), method, signature);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Count(IntPtr self, IntPtr selector, IntPtr panel) => _current?._urls.Length ?? 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr Item(IntPtr self, IntPtr selector, IntPtr panel, nint index) =>
        _current is { } current && index >= 0 && index < current._urls.Length ? current._urls[index] : IntPtr.Zero;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte Accept(IntPtr self, IntPtr selector, IntPtr panel) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Begin(IntPtr self, IntPtr selector, IntPtr panel)
    {
        ObjectiveC.Send(panel, "setDataSource:", _source);
        ObjectiveC.Send(panel, "setDelegate:", _source);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void End(IntPtr self, IntPtr selector, IntPtr panel)
    {
        ObjectiveC.Send(panel, "setDataSource:", IntPtr.Zero);
        ObjectiveC.Send(panel, "setDelegate:", IntPtr.Zero);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte HandleEvent(IntPtr self, IntPtr selector, IntPtr panel, IntPtr nativeEvent)
    {
        try
        {
            if (_current is not { _urls.Length: 1 } current || ObjectiveC.Send(nativeEvent, "type") != KeyDown) return 0;
            var key = (int)ObjectiveC.Send(nativeEvent, "keyCode") & 0xFFFF;
            if (key is < FirstArrowKey or > LastArrowKey) return 0;
            current._onKey?.Invoke((QuickLookKey)(key - FirstArrowKey));
            return 1;
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Unable to handle a key in Quick Look");
            return 0;
        }
    }
}
