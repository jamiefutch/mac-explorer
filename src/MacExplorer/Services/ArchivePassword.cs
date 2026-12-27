using System;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>Asks for the password of one archive when it is needed, and remembers it only as long as this object is used.</summary>
public sealed class ArchivePassword(Func<bool, CancellationToken, Task<string?>> ask)
{
    internal string? Value { get; private set; }
    internal bool IsVerified { get; set; }

    internal async Task AskAsync(CancellationToken cancellationToken)
    {
        var wasWrong = Value is not null;
        (Value, IsVerified) = (null, false);
        Value = await ask(wasWrong, cancellationToken) ?? throw new OperationCanceledException("No password was given.");
        cancellationToken.ThrowIfCancellationRequested();
    }
}
