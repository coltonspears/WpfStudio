using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.Runtime.Debugging;

/// <summary>
/// Method names suggested under "Break at function" as a name is typed. The search waits for a pause in typing, a newer
/// name cancels an older search, and any name can still be added: the debugger also takes names the solution does not declare.
/// </summary>
public sealed partial class DebuggerViewModel
{
    private CancellationTokenSource? functionSearch;

    /// <summary>
    /// Finds method names for a typed fragment, such as the workspace's symbol search. Set by the shell; without it nothing
    /// is suggested.
    /// </summary>
    public Func<string, CancellationToken, Task<IReadOnlyList<string>>>? FunctionNameSource { get; set; }

    /// <summary>How long typing must pause before a search starts. Tests set it to zero.</summary>
    public TimeSpan FunctionSearchDelay { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>The names found for the latest text; empty while there is none or nothing matched.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> FunctionNameSuggestions { get; set; } = [];

    partial void OnFunctionBreakpointNameChanged(string value)
    {
        functionSearch?.Cancel();
        functionSearch?.Dispose();
        functionSearch = null;
        var query = value.Trim();
        // A name picked from the list is not searched again, so the list it came from stays as it is.
        if (FunctionNameSuggestions.Contains(query, StringComparer.Ordinal)) return;
        if (FunctionNameSource is not { } source || query.Length < 2)
        {
            FunctionNameSuggestions = [];
            return;
        }
        functionSearch = new CancellationTokenSource();
        _ = SuggestFunctionNamesAsync(source, query, functionSearch.Token);
    }

    private async Task SuggestFunctionNamesAsync(Func<string, CancellationToken, Task<IReadOnlyList<string>>> source, string query, CancellationToken token)
    {
        try
        {
            if (FunctionSearchDelay > TimeSpan.Zero) await Task.Delay(FunctionSearchDelay, token);
            var names = await source(query, token);
            // Back on the thread that typed; a newer text has cancelled this one by then if it changed.
            if (!token.IsCancellationRequested) FunctionNameSuggestions = names;
        }
        catch (OperationCanceledException) { }
        // Suggestions are a convenience: a search that fails (no workspace loaded, the language service restarting) shows none.
        catch (Exception) when (!token.IsCancellationRequested)
        {
            FunctionNameSuggestions = [];
        }
    }
}
