namespace WpfStudio.Runtime.Debugging;

/// <summary>
/// A frame's values for the editor's inline values: its variables across its scopes, and the members of its <c>this</c> one level
/// down. <paramref name="Stop"/> grows from one stop to the next, so values read at two stops can be told apart.
/// </summary>
public sealed record DebugInlineFrameValues(int Stop, IReadOnlyList<DapVariable> Locals, IReadOnlyList<DapVariable> Members);

/// <summary>Reads for the values the editor shows at the end of lines while the program is stopped.</summary>
public sealed partial class DebuggerViewModel
{
    /// <summary>
    /// Raised on the UI thread after the selected frame's values were read again in place while stopped, as after a value is
    /// changed in the Locals list, a data tip, a watch or the Immediate window. Values shown elsewhere should be read again.
    /// </summary>
    public event EventHandler? ValuesRefreshed;

    private void RaiseValuesRefreshed() => ValuesRefreshed?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// The variables of <paramref name="frame"/> (at most <paramref name="maxLocals"/>) and, when one of them is <c>this</c> and
    /// has members, its first <paramref name="maxMembers"/> members, read the way the Locals list reads them. Null when the program
    /// is not stopped or runs on before the answers come: those values would no longer be the program's.
    /// </summary>
    public async Task<DebugInlineFrameValues?> ReadInlineValuesAsync(DebugFrame frame, int maxLocals, int maxMembers, CancellationToken cancellationToken = default)
    {
        if (!IsStopped) return null;
        int version = stopVersion;
        bool Current() => version == stopVersion && IsStopped;
        var scopes = await client.GetScopesAsync(frame.Id, cancellationToken);
        if (!Current()) return null;
        var locals = new List<DapVariable>();
        foreach (var scope in scopes.Where(scope => scope.VariablesReference > 0))
        {
            if (locals.Count >= maxLocals) break;
            locals.AddRange(await client.GetVariablesAsync(scope.VariablesReference, 0, maxLocals - locals.Count, cancellationToken));
            if (!Current()) return null;
        }
        IReadOnlyList<DapVariable> members = [];
        if (maxMembers > 0 && locals.Find(local => local.Name == "this" && local.VariablesReference > 0) is { } self)
        {
            members = await client.GetVariablesAsync(self.VariablesReference, 0, maxMembers, cancellationToken);
            if (!Current()) return null;
        }
        return new(version, locals, members);
    }
}
