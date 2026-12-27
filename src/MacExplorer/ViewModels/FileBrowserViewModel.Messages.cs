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

/// <summary>The status text and the cards of finished operations.</summary>
public partial class FileBrowserViewModel
{
    private void OnOperationHistoryChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        ClearMessagesCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    public void DismissOperation(FileOperationActivityViewModel? activity)
    {
        if (activity is null || activity.IsActive) return;
        OperationHistory.Remove(activity);
        if (OperationHistory.Count == 0 || !OperationHistory.Any(op => op.IsActive))
        {
            StatusMessage = string.Empty;
        }
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        NotifyAvailability();
    }

    [RelayCommand(CanExecute = nameof(HasCompletedOperations))]
    public void ClearCompletedOperations()
    {
        var completed = OperationHistory.Where(op => !op.IsActive).ToList();
        foreach (var op in completed)
        {
            OperationHistory.Remove(op);
        }
        if (OperationHistory.Count == 0 || !OperationHistory.Any(op => op.IsActive))
        {
            StatusMessage = string.Empty;
        }
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        NotifyAvailability();
    }

    [RelayCommand(CanExecute = nameof(HasStatusMessage))]
    public void ClearStatus()
    {
        StatusMessage = string.Empty;
    }

    /// <summary>Dismisses the status text and all completed operation cards; active operations keep running.</summary>
    [RelayCommand(CanExecute = nameof(HasDismissibleMessages))]
    public void ClearMessages()
    {
        ClearCompletedOperations();
        StatusMessage = string.Empty;
    }
}
