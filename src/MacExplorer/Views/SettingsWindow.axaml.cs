using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using MacExplorer.Input;
using MacExplorer.ViewModels;

namespace MacExplorer.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Opened += (_, _) =>
        {
            if (DataContext is SettingsViewModel settings) _ = settings.CheckFoldersAsync();
            this.FindControl<TabItem>("GeneralGroup")?.Focus(NavigationMethod.Tab);
        };
        Closing += (_, _) => { if (FocusManager?.GetFocusedElement() is TextBox { DataContext: FolderSetting folder }) _ = folder.CommitAsync(); };
        KeyDown += OnKeyDown;
    }

    public SettingsWindow(SettingsViewModel settings) : this() => DataContext = settings;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape && !(ExplorerShortcuts.TryResolve(e, out var action) && action == ExplorerAction.CloseTab)) return;
        e.Handled = true;
        Close();
    }

    private void OnFolderLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: FolderSetting folder }) _ = folder.CommitAsync();
    }

    private void OnFolderKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox { DataContext: FolderSetting folder }) return;
        e.Handled = true;
        _ = folder.CommitAsync();
    }

    private async void OnChooseFolderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: FolderSetting folder }) return;
        try
        {
            var chosen = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = folder.ChooseLabel });
            if (chosen.FirstOrDefault()?.TryGetLocalPath() is { } path) await folder.SetAsync(path);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Unable to choose a folder");
            folder.Error = ex.Message;
        }
    }
}
