using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;
using MacExplorer.Input;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;

namespace MacExplorer.Views;

/// <summary>The searchable list of color themes, which previews a theme before it is chosen.</summary>
internal sealed class ThemePicker(MainWindow window)
{
    private Flyout? _themeFlyout;
    private TextBox? _themeFilterBox;
    private ListBox? _themeListBox;
    private readonly List<ThemePickerItem> _allThemePickerItems = new();
    private bool _themeMenuReady;
    private bool _themeSelecting;

    private sealed record ThemePickerItem(string Id, string Name, string Group, bool IsSelected)
    {
        public string DisplayLabel => IsSelected ? $"✓  {Name}" : $"     {Name}";
        public string GroupLabel => Group;
    }

    public void Attach(ThemeService themes)
    {
        themes.Changed += OnThemesChanged;
        themes.Reloaded += OnThemesReloaded;
        window.Closed += (_, _) =>
        {
            themes.Changed -= OnThemesChanged;
            themes.Reloaded -= OnThemesReloaded;
            themes.CancelPreview();
        };
    }

    private void OnThemesChanged(object? sender, EventArgs e) => UpdateThemeChecks();
    private void OnThemesReloaded(object? sender, EventArgs e) => RebuildThemeItems();

    public void Build()
    {
        _themeFilterBox = new TextBox
        {
            PlaceholderText = "Filter themes…",
            Margin = new Avalonia.Thickness(0, 0, 0, 6)
        };
        AutomationProperties.SetName(_themeFilterBox, "Filter color themes");
        _themeFilterBox.TextChanged += (_, _) => ApplyThemeFilter();
        _themeFilterBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down)
            {
                e.Handled = true;
                MoveThemeSelection(1);
            }
            else if (e.Key == Key.Up)
            {
                e.Handled = true;
                MoveThemeSelection(-1);
            }
            else if (e.Key == Key.Enter && _themeListBox?.SelectedItem is ThemePickerItem item)
            {
                e.Handled = true;
                CommitThemeSelection(item.Id);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _themeFlyout?.Hide();
            }
        };

        _themeListBox = new ListBox
        {
            MaxHeight = 360,
            MinWidth = 280,
            BorderThickness = new Avalonia.Thickness(0),
            Background = Avalonia.Media.Brushes.Transparent
        };
        AutomationProperties.SetName(_themeListBox, "Color themes");
        _themeListBox.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ThemePickerItem>((item, _) =>
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 12,
                Margin = new Avalonia.Thickness(4, 2)
            };
            var nameText = new TextBlock
            {
                Text = item?.DisplayLabel ?? string.Empty,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
            };
            var groupText = new TextBlock
            {
                Text = item?.GroupLabel ?? string.Empty,
                FontSize = 11,
                Opacity = 0.65,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            Grid.SetColumn(groupText, 1);
            grid.Children.Add(nameText);
            grid.Children.Add(groupText);
            grid.PointerEntered += (_, _) =>
            {
                if (_themeMenuReady && item is not null)
                    App.Themes?.Preview(item.Id);
            };
            return grid;
        });
        _themeListBox.SelectionChanged += (_, _) =>
        {
            if (!_themeMenuReady || _themeSelecting) return;
            if (_themeListBox.SelectedItem is ThemePickerItem item)
                App.Themes?.Preview(item.Id);
        };
        _themeListBox.Tapped += (_, e) =>
        {
            if (e.Source is not Avalonia.Visual visual) return;
            var listItem = visual.GetVisualAncestors().Prepend(visual).OfType<ListBoxItem>().FirstOrDefault();
            if (listItem?.DataContext is ThemePickerItem item)
            {
                e.Handled = true;
                CommitThemeSelection(item.Id);
            }
        };
        _themeListBox.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Down)
            {
                e.Handled = true;
                MoveThemeSelection(1);
            }
            else if (e.Key == Key.Up)
            {
                e.Handled = true;
                MoveThemeSelection(-1);
            }
            else if (e.Key == Key.Enter && _themeListBox.SelectedItem is ThemePickerItem item)
            {
                e.Handled = true;
                CommitThemeSelection(item.Id);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _themeFlyout?.Hide();
            }
        }, RoutingStrategies.Tunnel);

        var editButton = new Button { Content = "Edit Themes…", Padding = new Avalonia.Thickness(8, 4) };
        editButton.PointerEntered += (_, _) => App.Themes?.CancelPreview();
        editButton.Click += async (_, _) =>
        {
            _themeFlyout?.Hide();
            if (App.Themes is { } themes)
                await window.RunGuardedAsync(() => new ShellOpenService().OpenAsync(themes.Path));
        };
        var reloadButton = new Button { Content = "Reload Themes", Padding = new Avalonia.Thickness(8, 4) };
        reloadButton.PointerEntered += (_, _) => App.Themes?.CancelPreview();
        reloadButton.Click += async (_, _) =>
        {
            if (App.Themes is not { } themes) return;
            await window.RunGuardedAsync(async () =>
            {
                themes.Reload();
                if (themes.Error is { } error) await window.Dialogs.ShowMessageAsync("Could not load themes", error);
            });
        };

        var footer = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 6,
            Margin = new Avalonia.Thickness(0, 6, 0, 0),
            Children = { editButton, reloadButton }
        };

        var content = new DockPanel
        {
            MinWidth = 300,
            Children =
            {
                _themeFilterBox,
                footer,
                _themeListBox
            }
        };
        DockPanel.SetDock(_themeFilterBox, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);

        _themeFlyout = new Flyout { Content = content };
        _themeFlyout.Opened += (_, _) =>
        {
            _themeMenuReady = false;
            _themeFilterBox.Text = string.Empty;
            ApplyThemeFilter();
            Dispatcher.UIThread.Post(() =>
            {
                _themeMenuReady = true;
                _themeFilterBox.Focus();
            }, DispatcherPriority.Input);
        };
        _themeFlyout.Closed += (_, _) =>
        {
            _themeMenuReady = false;
            App.Themes?.CancelPreview();
        };

        if (window.FindControl<Button>("ThemeButton") is { } button)
            button.Click += OnThemeButtonClick;
        RebuildThemeItems();
    }

    private void CommitThemeSelection(string id)
    {
        if (App.Themes is not { } themes) return;
        _themeSelecting = true;
        try
        {
            themes.Select(id);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Unable to select theme {ThemeId}", id);
            if (window.ViewModel is { } vm) vm.ActiveBrowser.StatusMessage = $"Could not save theme selection: {ex.Message}";
        }
        finally
        {
            _themeSelecting = false;
        }
        UpdateThemeChecks();
        _themeFlyout?.Hide();
    }

    private void OnThemeButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_themeFlyout is null || sender is not Control control) return;
        if (_themeFlyout.IsOpen) _themeFlyout.Hide();
        else _themeFlyout.ShowAt(control);
    }

    public TextBox? FilterBox => _themeFilterBox;
    public ListBox? List => _themeListBox;

    public void Open()
    {
        if (_themeFlyout is null || window.FindControl<Button>("ThemeButton") is not { } button) return;
        _themeFlyout.ShowAt(button);
    }

    private void RebuildThemeItems()
    {
        if (App.Themes is not { } themes) return;
        _allThemePickerItems.Clear();
        _allThemePickerItems.Add(new ThemePickerItem("system", "System", "System",
            string.Equals(themes.SelectedId, "system", StringComparison.OrdinalIgnoreCase)));
        foreach (var entry in themes.Catalog)
        {
            _allThemePickerItems.Add(new ThemePickerItem(entry.Id, entry.Name, entry.Group,
                string.Equals(themes.SelectedId, entry.Id, StringComparison.OrdinalIgnoreCase)));
        }
        ApplyThemeFilter();
    }

    private void MoveThemeSelection(int delta)
    {
        if (_themeListBox is not { ItemCount: > 0 }) return;
        var count = _themeListBox.ItemCount;
        var current = _themeListBox.SelectedIndex;
        var next = current < 0
            ? (delta > 0 ? 0 : count - 1)
            : Math.Clamp(current + delta, 0, count - 1);
        _themeListBox.SelectedIndex = next;
        _themeListBox.ScrollIntoView(next);
        if (_themeListBox.IsKeyboardFocusWithin
            && _themeListBox.ContainerFromIndex(next) is Control container)
            container.Focus();
    }

    private void ApplyThemeFilter()
    {
        if (_themeListBox is null) return;
        var previousId = (_themeListBox.SelectedItem as ThemePickerItem)?.Id;
        var query = _themeFilterBox?.Text?.Trim();
        var filtered = string.IsNullOrWhiteSpace(query)
            ? _allThemePickerItems
            : _allThemePickerItems
                .Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || item.Group.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
        _themeSelecting = true;
        try
        {
            _themeListBox.ItemsSource = filtered;
            var index = -1;
            if (!string.IsNullOrEmpty(previousId))
                index = filtered.FindIndex(item => string.Equals(item.Id, previousId, StringComparison.OrdinalIgnoreCase));
            if (index < 0 && filtered.Count > 0)
            {
                if (!string.IsNullOrWhiteSpace(query))
                    index = 0;
                else
                    index = filtered.FindIndex(item => item.IsSelected);
            }
            _themeListBox.SelectedIndex = index;
            if (index >= 0) _themeListBox.ScrollIntoView(index);
        }
        finally
        {
            _themeSelecting = false;
        }
    }

    private void UpdateThemeChecks()
    {
        if (App.Themes is not { } themes) return;
        for (var i = 0; i < _allThemePickerItems.Count; i++)
        {
            var entry = _allThemePickerItems[i];
            var selected = string.Equals(themes.SelectedId, entry.Id, StringComparison.OrdinalIgnoreCase);
            if (entry.IsSelected != selected)
                _allThemePickerItems[i] = entry with { IsSelected = selected };
        }
        ApplyThemeFilter();
    }
}
