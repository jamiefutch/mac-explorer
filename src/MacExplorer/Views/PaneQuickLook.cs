using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using MacExplorer.Services;

namespace MacExplorer.Views;

/// <summary>Connects one pane to Quick Look, which follows the selection of the pane that opened it.</summary>
internal sealed class PaneQuickLook(Func<IReadOnlyList<string>> getSelection, Action<QuickLookKey> move, Action<string> showMessage)
{
    private string[] _shown = [];
    private bool _isFollowQueued;
    private int _version;

    internal Func<string, bool> IsOnlyInCloud { get; init; } = ItemProperties.IsOnlyInCloud;

    private bool IsShowing => App.QuickLook is { } panel && ReferenceEquals(panel.Owner, this) && panel.IsOpen;

    public Task ToggleAsync()
    {
        if (App.QuickLook is not { IsOpen: true } panel) return ShowAsync();
        _version++;
        panel.Close();
        return Task.CompletedTask;
    }

    public void OnSelectionChanged()
    {
        if (_isFollowQueued || !IsShowing) return;
        _isFollowQueued = true;
        Dispatcher.UIThread.Post(async () =>
        {
            _isFollowQueued = false;
            if (IsShowing && !getSelection().SequenceEqual(_shown)) await ShowAsync();
        });
    }

    public void Detach()
    {
        _version++;
        if (IsShowing) App.QuickLook!.Close();
    }

    private async Task ShowAsync()
    {
        var version = ++_version;
        var selected = getSelection().ToArray();
        var local = await Task.Run(() => selected.Where(path => !IsOnlyInCloud(path)).ToArray());
        if (version != _version || App.QuickLook is not { } panel) return;
        _shown = selected;
        if (local.Length > 0) panel.Show(this, local, move);
        else
        {
            if (IsShowing) panel.Close();
            if (selected.Length > 0) showMessage("Not downloaded from the cloud, so there is no preview. Open the file to download it.");
        }
    }
}
