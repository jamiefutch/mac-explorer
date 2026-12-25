using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Serilog;

namespace MacExplorer.Services;

internal sealed class QuitConfirmation(Func<IReadOnlyList<MainWindow>> windows, Action quit)
{
    private bool _pending;

    public void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        if (windows().Count == 0 || (!_pending && !windows().Any(window => window.HasRunningOperation))) return;
        e.Cancel = true;
        if (_pending)
        {
            windows().FirstOrDefault(window => window.PendingStop is not null)?.BringForward();
            return;
        }
        _pending = true;
        Dispatcher.UIThread.Post(async () =>
        {
            if (await ConfirmAsync() && windows().Count > 0) quit();
        });
    }

    private async Task<bool> ConfirmAsync()
    {
        try
        {
            while (true)
            {
                var asking = windows().FirstOrDefault(window => window.PendingStop is not null);
                if (asking?.PendingStop is { } pending)
                {
                    asking.BringForward();
                    if (!await pending) return false;
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    continue;
                }
                var running = windows().Where(window => window.HasRunningOperation).ToArray();
                if (running.Length == 0) return true;
                var owner = running.FirstOrDefault(window => window.IsActive) ?? running[0];
                if (!await owner.ConfirmQuitAsync(running.All(window => window.IsOnlyCopying), async () =>
                        (await Task.WhenAll(windows().ToArray().Select(window => window.StopOperationsAsync()))).All(succeeded => succeeded)))
                    return false;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Unable to confirm quitting");
            return false;
        }
        finally { _pending = false; }
    }
}
