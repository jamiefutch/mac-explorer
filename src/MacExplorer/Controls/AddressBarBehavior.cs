using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MacExplorer.ViewModels;

namespace MacExplorer.Controls;

/// <summary>Small UI-only address affordances; navigation stays in window commands.</summary>
public sealed class AddressBarBehavior : AvaloniaObject
{
    public static readonly AttachedProperty<bool> EditOnClickProperty =
        AvaloniaProperty.RegisterAttached<AddressBarBehavior, Button, bool>("EditOnClick");
    public static readonly AttachedProperty<bool> FollowEndProperty =
        AvaloniaProperty.RegisterAttached<AddressBarBehavior, ScrollViewer, bool>("FollowEnd");

    static AddressBarBehavior()
    {
        EditOnClickProperty.Changed.AddClassHandler<Button>((button, change) =>
        {
            button.Click -= EditAddress;
            if (change.GetNewValue<bool>()) button.Click += EditAddress;
        });
        FollowEndProperty.Changed.AddClassHandler<ScrollViewer>((viewer, change) =>
        {
            viewer.ScrollChanged -= FollowExtent;
            if (change.GetNewValue<bool>()) viewer.ScrollChanged += FollowExtent;
        });
    }

    public static bool GetEditOnClick(Button target) => target.GetValue(EditOnClickProperty);
    public static void SetEditOnClick(Button target, bool value) => target.SetValue(EditOnClickProperty, value);
    public static bool GetFollowEnd(ScrollViewer target) => target.GetValue(FollowEndProperty);
    public static void SetFollowEnd(ScrollViewer target, bool value) => target.SetValue(FollowEndProperty, value);

    private static void EditAddress(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || TopLevel.GetTopLevel(button) is not Window window ||
            window.DataContext is not MainWindowViewModel vm) return;
        vm.IsAddressEditing = true;
        Dispatcher.UIThread.Post(() =>
        {
            var editor = window.FindControl<TextBox>("AddressTextBox");
            editor?.Focus();
            editor?.SelectAll();
        });
    }

    private static void FollowExtent(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is ScrollViewer viewer && (e.ExtentDelta.X != 0 || e.ViewportDelta.X != 0))
            viewer.Offset = new Vector(viewer.Extent.Width, 0);
    }
}
