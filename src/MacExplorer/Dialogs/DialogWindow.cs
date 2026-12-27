using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.Dialogs;

/// <summary>What all dialogs share.</summary>
internal static class DialogWindow
{
    public static Window Create(string title)
    {
        var window = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        window.Classes.Add("explorerDialog");
        window.Bind(Window.BackgroundProperty, window.GetResourceObservable("ExplorerSurfaceBrush"), Avalonia.Data.BindingPriority.Style);
        window.Bind(Window.ForegroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ExplorerTextBrush"));
        return window;
    }

    public static bool IsOwnerClosing(WindowClosingEventArgs e) => e.CloseReason != WindowCloseReason.WindowClosing;
}
