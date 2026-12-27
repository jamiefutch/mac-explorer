using Avalonia.Controls;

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
