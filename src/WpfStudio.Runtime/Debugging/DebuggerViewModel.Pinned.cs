using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Debugging.DebugInline;

namespace WpfStudio.Runtime.Debugging;

/// <summary>Expressions kept on a line of code, whose values the editor shows there at every stop in the member around the line.</summary>
public sealed partial class DebuggerViewModel
{
    /// <summary>The pinned expressions of the workspace changed. Moving with an edit is no such change.</summary>
    public event EventHandler? PinnedChanged;

    public bool HasPinned => store.Pinned.Count > 0;

    /// <summary>The expressions pinned in a file, in the order they were pinned.</summary>
    public IReadOnlyList<PinnedExpression> PinnedIn(string path) =>
        [.. store.Pinned.Where(pin => string.Equals(pin.Path, path, StringComparison.OrdinalIgnoreCase))];

    public bool IsPinned(string path, int line, string expression) =>
        PinnedIn(path).Any(pin => pin.Line == line && pin.Expression == expression);

    /// <summary>Pins an expression to a line, or takes it off. True when it is pinned now.</summary>
    public async Task<bool> TogglePinAsync(string path, int line, string expression)
    {
        path = Path.GetFullPath(path);
        expression = expression.Trim();
        bool pinned = store.Pinned.RemoveAll(pin => pin.Line == line && pin.Expression == expression && string.Equals(pin.Path, path, StringComparison.OrdinalIgnoreCase)) == 0;
        if (pinned) store.Pinned.Add(new PinnedExpression(path, line, expression));
        await SavePinnedAsync();
        return pinned;
    }

    [RelayCommand(CanExecute = nameof(HasPinned))]
    private async Task ClearPinnedAsync()
    {
        store.Pinned.Clear();
        await SavePinnedAsync();
    }

    private Task SavePinnedAsync()
    {
        ClearPinnedCommand.NotifyCanExecuteChanged();
        PinnedChanged?.Invoke(this, EventArgs.Empty);
        return GuardAsync(store.SaveAsync);
    }

    /// <summary>
    /// The values of <paramref name="expressions"/> in <paramref name="frame"/>, by expression. One the frame cannot evaluate, as
    /// before its variable is declared, has none. Null when the program is not stopped or runs on before the answers come.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>?> ReadPinnedAsync(DebugFrame frame, IEnumerable<string> expressions, CancellationToken cancellationToken = default)
    {
        if (!IsStopped) return null;
        int version = stopVersion;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var expression in expressions.Distinct(StringComparer.Ordinal))
        {
            try { values[expression] = (await client.EvaluateAsync(expression, frame.Id, "hover", cancellationToken)).Result; }
            catch (Exception exception) when (exception is not OperationCanceledException) { }
            if (version != stopVersion || !IsStopped) return null;
        }
        return values;
    }
}
