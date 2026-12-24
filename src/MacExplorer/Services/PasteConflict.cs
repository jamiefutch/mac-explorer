using System;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public enum PasteConflictAction { KeepBoth, Replace, Skip, Cancel }

public sealed record PasteConflict(string SourcePath, string DestinationPath, int RemainingCount);
public sealed record PasteConflictDecision(PasteConflictAction Action, bool ApplyToAll = false);

/// <summary>Asks what to do with an existing item. May be called from a background thread.</summary>
public delegate Task<PasteConflictDecision?> PasteConflictResolver(PasteConflict conflict, CancellationToken cancellationToken);

/// <summary>Remembers an "apply to all" answer for the rest of one transfer.</summary>
public sealed class PasteConflictSession
{
    private readonly PasteConflictResolver? _resolver;
    private PasteConflictAction? _remembered;

    public PasteConflictSession(PasteConflictResolver? resolver) => _resolver = resolver;

    /// <exception cref="OperationCanceledException">The user cancelled the transfer.</exception>
    public async Task<PasteConflictAction> ResolveAsync(PasteConflict conflict, CancellationToken cancellationToken)
    {
        if (_remembered is { } remembered) return remembered;
        // Without anyone to ask, keep both items: nothing is ever replaced silently.
        if (_resolver is null || await _resolver(conflict, cancellationToken) is not { } decision)
            return PasteConflictAction.KeepBoth;
        if (decision.Action == PasteConflictAction.Cancel) throw new OperationCanceledException();
        if (decision.ApplyToAll) _remembered = decision.Action;
        return decision.Action;
    }
}
