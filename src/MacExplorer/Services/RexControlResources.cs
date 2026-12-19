using System.Collections.Generic;
using Avalonia.Media;

namespace MacExplorer.Services;

internal static class RexControlResources
{
    // Avalonia 11 Fluent and DataGrid consume these resources inside their control templates.
    public static void Add(ThemeDefinition theme, Dictionary<string, object> resources)
    {
        Color ColorFor(string role) => Color.Parse(theme.Colors[role]);

        void Brush(string role, params string[] keys)
        {
            var brush = new SolidColorBrush(ColorFor(role));
            resources["Explorer" + role + "Brush"] = brush;
            foreach (var key in keys) resources[key] = brush;
        }

        Brush("Raised", "MenuFlyoutPresenterBackground", "FlyoutPresenterBackground", "ToolTipBackground", "ComboBoxDropDownBackground");
        Brush("Chrome", "DataGridColumnHeaderBackgroundBrush");
        Brush("StrongBorder", "MenuFlyoutPresenterBorderBrush", "FlyoutPresenterBorderBrush", "ToolTipBorderBrush", "TextControlBorderBrushPointerOver",
            "ComboBoxDropDownBorderBrush", "ComboBoxBorderBrushPointerOver");
        Brush("Border", "ButtonBorderBrush", "TextControlBorderBrush", "DataGridGridLinesBrush", "ComboBoxBorderBrush");
        Brush("Control", "ButtonBackground", "ButtonBackgroundDisabled", "TextControlBackground", "TextControlBackgroundDisabled",
            "ScrollBarTrackFill", "ComboBoxBackground", "ComboBoxBackgroundDisabled");
        Brush("Hover", "ButtonBackgroundPointerOver", "MenuFlyoutItemBackgroundPointerOver",
            "SystemControlHighlightListLowBrush", "ComboBoxBackgroundPointerOver", "ComboBoxItemBackgroundPointerOver");
        Brush("Pressed", "ButtonBackgroundPressed", "MenuFlyoutItemBackgroundPressed",
            "SystemControlHighlightListMediumBrush", "ComboBoxBackgroundPressed", "ComboBoxItemBackgroundPressed");
        Brush("OverlayControl", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused");
        Brush("Text", "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed",
            "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused",
            "MenuFlyoutItemForeground", "MenuFlyoutItemForegroundPressed", "MenuFlyoutItemForegroundPointerOver",
            "ToolTipForeground", "HighlightForegroundBrush", "ComboBoxForeground", "ComboBoxForegroundFocused",
            "ComboBoxForegroundFocusedPressed", "ComboBoxItemForeground", "ComboBoxItemForegroundPointerOver",
            "ComboBoxItemForegroundPressed", "ComboBoxDropDownGlyphForeground");
        Brush("Muted", "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundFocused",
            "TextControlPlaceholderForegroundPointerOver", "MenuFlyoutItemKeyboardAcceleratorTextForeground",
            "ButtonForegroundDisabled", "TextControlForegroundDisabled", "TextControlPlaceholderForegroundDisabled",
            "MenuFlyoutItemForegroundDisabled", "DataGridColumnHeaderForegroundBrush", "ComboBoxForegroundDisabled",
            "ComboBoxItemForegroundDisabled", "ComboBoxItemForegroundSelectedDisabled", "ComboBoxDropDownGlyphForegroundDisabled");
        Brush("AccentSolid");
        Brush("OnAccent");
        Brush("Selected", "SystemControlHighlightListAccentLowBrush", "SystemControlHighlightListAccentMediumBrush",
            "SystemControlHighlightListAccentHighBrush", "DataGridRowSelectedBackgroundBrush",
            "DataGridRowSelectedHoveredBackgroundBrush", "ComboBoxItemBackgroundSelected",
            "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundSelectedPressed");
        Brush("OnSelected", "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPointerOver",
            "ComboBoxItemForegroundSelectedPressed");
        Brush("InactiveSelection", "DataGridRowSelectedUnfocusedBackgroundBrush",
            "DataGridRowSelectedHoveredUnfocusedBackgroundBrush");
        Brush("Focus", "SystemControlFocusVisualPrimaryBrush", "TextControlBorderBrushFocused",
            "DataGridCellFocusVisualPrimaryBrush", "DataGridCurrencyVisualPrimaryBrush", "ComboBoxBackgroundBorderBrushFocused");
        Brush("TextSelection", "TextControlSelectionHighlightColor");
        Brush("OnTextSelection");
        Brush("Danger", "DataGridCellInvalidBrush");
        Brush("DangerFill", "DataGridRowInvalidBrush");
        Brush("OnDanger");
        Brush("ScrollThumb", "ScrollBarThumbFillPointerOver", "ScrollBarThumbFillPressed", "ScrollBarForeground");

        resources["ScrollBarThumbBackgroundColor"] = ColorFor("StrongBorder");
        resources["TextControlPlaceholderOpacity"] = 1.0;
        resources["DataGridRowHoveredBackgroundColor"] = ColorFor("Hover");
        foreach (var state in new[] { "", "Hovered", "Unfocused", "HoveredUnfocused" })
            resources["DataGridRowSelected" + state + "BackgroundOpacity"] = 1.0;

        var header = ColorFor("Chrome");
        foreach (var (state, role) in new[] { ("Hovered", "Hover"), ("Pressed", "Pressed"), ("Dragged", "Pressed") })
        {
            var tint = ColorFor(role);
            resources["DataGridColumnHeader" + state + "BackgroundBrush"] =
                new SolidColorBrush(RexThemes.Mix(header, tint, tint.A / 255.0));
        }
    }
}
