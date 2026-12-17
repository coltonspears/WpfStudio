namespace WpfStudio.Runtime.Debugging;

/// <summary>The stopped program as the debugger reports it: the stack of the stopped thread and the locals of one frame.</summary>
/// <param name="MoreLocals">The frame has more locals than were asked for.</param>
public sealed record DebugSnapshot(int ThreadId, IReadOnlyList<DebugFrame> Frames, IReadOnlyList<DapVariable> Locals, bool MoreLocals);

/// <summary>
/// Reads for callers that need an answer they can trust, such as the IDE's tools for agents. They ask the debugger
/// directly and finish with the answer, where the pane's rows fill in after a selection and come in pages of 200.
/// </summary>
public sealed partial class DebuggerViewModel
{
    /// <summary>The stack of the stopped thread and the locals of the frame at <paramref name="frameIndex"/>, across its scopes.</summary>
    /// <exception cref="InvalidOperationException">The program is not stopped, runs on while it is read, or has no such frame.</exception>
    public async Task<DebugSnapshot> ReadStoppedStateAsync(int frameIndex, int maxFrames, int maxLocals, CancellationToken cancellationToken = default)
    {
        int version = StoppedVersion(), thread = threadId;
        var frames = await client.GetStackTraceAsync(thread, Math.Max(maxFrames, frameIndex + 1), cancellationToken);
        RequireStillStopped(version);
        if (frameIndex >= frames.Count) throw new InvalidOperationException($"The stack has {frames.Count} frames; there is no frame {frameIndex}.");
        var locals = new List<DapVariable>();
        var scopes = maxLocals > 0 ? await client.GetScopesAsync(frames[frameIndex].Id, cancellationToken) : [];
        RequireStillStopped(version);
        foreach (var scope in scopes.Where(scope => scope.VariablesReference > 0))
        {
            if (locals.Count > maxLocals) break;
            locals.AddRange(await client.GetVariablesAsync(scope.VariablesReference, 0, maxLocals + 1 - locals.Count, cancellationToken));
            RequireStillStopped(version);
        }
        return new(thread, [.. frames.Take(maxFrames)], [.. locals.Take(maxLocals)], locals.Count > maxLocals);
    }

    /// <summary>
    /// Members <paramref name="start"/> to <paramref name="start"/> + <paramref name="count"/> of the value with
    /// <paramref name="reference"/>, as the debugger lists them. The reference is valid until the program runs again.
    /// </summary>
    /// <exception cref="InvalidOperationException">The program is not stopped, or runs on while it is read.</exception>
    public async Task<IReadOnlyList<DapVariable>> ReadVariablesAsync(int reference, int start, int count, CancellationToken cancellationToken = default)
    {
        int version = StoppedVersion();
        var variables = await client.GetVariablesAsync(reference, start, count, cancellationToken);
        RequireStillStopped(version);
        return variables;
    }

    private int StoppedVersion() => IsStopped ? stopVersion : throw new InvalidOperationException("The program is not stopped.");

    private void RequireStillStopped(int version)
    {
        if (version != stopVersion || !IsStopped) throw new InvalidOperationException("The program ran on while its state was being read. Read it again.");
    }
}
