using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>Searches the folder and shows matches while more are found.</summary>
public partial class FileBrowserViewModel
{
    private CancellationTokenSource? _searchCts;
    private long _searchGeneration;
    private long? _deferredSearchGeneration;
    private bool _suppressQuery;

    partial void OnSearchQueryChanged(string value)
    {
        if (_suppressQuery) return;
        _ = StartSearchAsync(value, true);
    }

    [RelayCommand]
    private Task SearchAsync() => StartSearchAsync(SearchQuery, false);
    [RelayCommand(CanExecute = nameof(CanCancelSearch))]
    private void CancelSearch()
    {
        if (!IsSearching || !HasPartialResults) { ClearSearch(); return; }
        StopSearch();
        _searchService.ClearCache(CurrentPath);
        _ = AnnotateAsync();
        RunInBackground(UpdateClipboardAsync, "Clipboard refresh");
        StatusMessage = $"Search stopped. {_unfiltered.Count} found so far; the results are incomplete.";
        NotifyAvailability();
    }
    private void ClearSearch()
    {
        StopSearch();
        _searchService.ClearCache(CurrentPath);
        SetQuerySilently(string.Empty);
        ShowListing();
    }
    private void ShowListing()
    {
        IsShowingSearchResults = false;
        ReplaceFiles(_listing);
        _ = AnnotateAsync();
        StatusMessage = string.Empty;
        if (_listingIsStale) RunInBackground(() => RefreshIfAffectedAsync(new[] { CurrentPath }), "Live refresh");
    }
    private void StopSearch()
    {
        ++_searchGeneration;
        _deferredSearchGeneration = null;
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
        HasPartialResults = false;
        IsSearching = false;
    }
    private void SetQuerySilently(string query)
    {
        _suppressQuery = true;
        try { SearchQuery = query; }
        finally { _suppressQuery = false; }
        NotifyAvailability();
    }
    private async Task StartSearchAsync(string query, bool debounce)
    {
        StopSearch();
        if (_disposed) return;
        if (IsWorking)
        {
            if (!string.IsNullOrWhiteSpace(query)) _deferredSearchGeneration = _searchGeneration;
            NotifyAvailability();
            return;
        }
        if (string.IsNullOrWhiteSpace(query))
        {
            _searchService.ClearCache(CurrentPath);
            ShowListing();
            return;
        }
        if (string.IsNullOrWhiteSpace(CurrentPath)) return;
        var path = CurrentPath;
        var generation = _searchGeneration;
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var token = cts.Token;
        IsSearching = true;
        const string searching = "Searching…";
        var followsOperation = HasRunningOperation;
        StatusMessage = searching;
        bool MayReport() => !followsOperation || StatusMessage.Length == 0 || StatusMessage.StartsWith(searching, StringComparison.Ordinal);
        var shown = new List<FileSystemObject>();
        var finished = false;
        void Show(IReadOnlyList<object> batch)
        {
            if (finished || generation != _searchGeneration || !IsSearching || !PathSafety.Comparer.Equals(path, CurrentPath) || query != SearchQuery) return;
            var first = shown.Count == 0;
            var items = batch.OfType<FileSystemObject>().ToList();
            foreach (var item in items) item.Location = RelativeLocation(path, item.Path);
            shown.AddRange(items);
            if (first)
            {
                IsShowingSearchResults = true;
                HasPartialResults = true;
                ReplaceFiles(shown);
            }
            else
            {
                foreach (var item in items.Where(IsShown)) Files.Add(item);
                InvalidateSummary();
            }
            if (MayReport()) StatusMessage = $"{searching} {shown.Count} found";
        }
        var progress = Avalonia.Application.Current is null ? null : new SearchBatches(batch => Dispatcher.UIThread.Post(() => Show(batch)));
        try
        {
            if (debounce) await Task.Delay(300, token);
            var results = await _searchService.SearchAsync(query, path, token, progress);
            token.ThrowIfCancellationRequested();
            if (generation != _searchGeneration || !PathSafety.Comparer.Equals(path, CurrentPath) || query != SearchQuery) return;
            var items = results.OfType<FileSystemObject>().ToList();
            if (shown.Count > 0)
            {
                Show(items.GetRange(shown.Count, items.Count - shown.Count));
                RunInBackground(UpdateClipboardAsync, "Clipboard refresh");
            }
            else
            {
                foreach (var item in items) item.Location = RelativeLocation(path, item.Path);
                IsShowingSearchResults = true;
                await ReplaceFilesBatchedAsync(items, null, token);
            }
            finished = true;
            _ = AnnotateAsync();
            var warnings = (results as SearchResults)?.Warnings.Count ?? 0;
            if (MayReport()) StatusMessage = $"Found {Files.Count} items" + (warnings > 0 ? $"; {warnings} folders could not be read. {(results as SearchResults)!.Warnings[0]}" : "");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Search failed for query {Query}", query);
            if (generation == _searchGeneration && MayReport()) StatusMessage = $"Search failed: {ex.Message}";
        }
        finally
        {
            if (generation == _searchGeneration) { IsSearching = false; HasPartialResults = false; _searchCts = null; }
            cts.Dispose();
        }
    }
    private sealed class SearchBatches(Action<IReadOnlyList<object>> show) : IProgress<IReadOnlyList<object>>
    {
        public void Report(IReadOnlyList<object> value) => show(value);
    }

    private static string RelativeLocation(string root, string path) =>
        Path.GetDirectoryName(path) is { } folder && Path.GetRelativePath(root, folder) is var relative && relative != "." ? relative : string.Empty;

    private Task ResumeDeferredSearchAsync()
    {
        var generation = _deferredSearchGeneration;
        _deferredSearchGeneration = null;
        // Query edits replace this request; cancellation invalidates it. Never
        // resurrect a query captured before an asynchronous directory load.
        return generation == _searchGeneration && !string.IsNullOrWhiteSpace(SearchQuery)
            ? StartSearchAsync(SearchQuery, false) : Task.CompletedTask;
    }
}
