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
using static MacExplorer.Dialogs.DialogWindow;

namespace MacExplorer.Dialogs;

/// <summary>Renames several items with a live preview.</summary>
internal static class BatchRenameDialog
{
    public static async Task ShowAsync(Window owner, IReadOnlyList<string> paths, Func<IReadOnlyList<BatchRenameItem>, Task> apply)
    {
        var dialog = Create($"Rename {paths.Count} items");
        dialog.Width = 620;
        var find = new TextBox { PlaceholderText = "Find" };
        var replace = new TextBox { PlaceholderText = "Replace with" };
        var prefix = new TextBox { PlaceholderText = "Add before name" };
        var suffix = new TextBox { PlaceholderText = "Add after name" };
        var number = new CheckBox { Content = "Number the items, starting at" };
        var start = new NumericUpDown { Minimum = 0, Maximum = 1_000_000, Value = 1, Increment = 1, FormatString = "0", Width = 130 };
        foreach (var (input, name) in new (Control, string)[] { (find, "Find"), (replace, "Replace with"),
            (prefix, "Add before name"), (suffix, "Add after name"), (start, "First number") })
            Avalonia.Automation.AutomationProperties.SetName(input, name);
        var preview = new ListBox { Height = 240 };
        preview.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<BatchRenameItem>((item, _) =>
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,24,*") };
            if (item is null) return row;
            var arrow = new TextBlock { Text = "→", HorizontalAlignment = HorizontalAlignment.Center };
            var renamed = new TextBlock
            {
                Text = item.Error is null ? item.NewName : $"{item.NewName} — {item.Error}",
                TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, Opacity = item.IsChanged ? 1 : 0.5
            };
            if (item.Error is not null) renamed.Classes.Add("error");
            Grid.SetColumn(arrow, 1);
            Grid.SetColumn(renamed, 2);
            row.Children.Add(new TextBlock { Text = item.OldName, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
            row.Children.Add(arrow);
            row.Children.Add(renamed);
            return row;
        });
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        var accept = new Button { Content = "Rename", IsDefault = true, MinWidth = 88 };
        accept.Classes.Add("primary");
        IReadOnlyList<BatchRenameItem> plan = Array.Empty<BatchRenameItem>();
        var busy = false;
        void Update()
        {
            plan = BatchRename.Plan(paths, new BatchRenameOptions(find.Text ?? "", replace.Text ?? "", prefix.Text ?? "",
                suffix.Text ?? "", number.IsChecked == true, (int)(start.Value ?? 1)));
            preview.ItemsSource = plan;
            var errors = plan.Count(item => item.Error is not null);
            var changed = plan.Count(item => item.IsChanged);
            status.Text = errors > 0 ? $"{errors} name(s) need attention." : $"{changed} of {plan.Count} items will be renamed.";
            accept.IsEnabled = !busy && errors == 0 && changed > 0;
        }
        foreach (var input in new[] { find, replace, prefix, suffix }) input.TextChanged += (_, _) => Update();
        number.IsCheckedChanged += (_, _) => Update();
        start.ValueChanged += (_, _) => Update();
        cancel.Click += (_, _) => dialog.Close();
        dialog.Closing += (_, e) => { if (busy && !IsOwnerClosing(e)) e.Cancel = true; };
        accept.Click += async (_, _) =>
        {
            if (busy) return;
            busy = true;
            accept.IsEnabled = cancel.IsEnabled = false;
            string? failure = null;
            try { await apply(plan); }
            catch (Exception ex) { failure = ex.Message; }
            busy = false;
            cancel.IsEnabled = true;
            if (failure is null) { dialog.Close(); return; }
            Update();
            status.Text = failure;
        };
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 8 };
        foreach (var (input, column, row) in new[] { (find, 0, 0), (replace, 1, 0), (prefix, 0, 1), (suffix, 1, 1) })
        {
            Grid.SetColumn(input, column);
            Grid.SetRow(input, row);
            fields.Children.Add(input);
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 12,
            Children =
            {
                fields,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { number, start } },
                preview, status,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { cancel, accept } }
            }
        };
        Update();
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() => find.Focus(), DispatcherPriority.Input);
        await dialog.ShowDialog(owner);
    }
}
