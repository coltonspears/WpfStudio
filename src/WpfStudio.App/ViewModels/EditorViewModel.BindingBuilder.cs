using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>The binding builder's question to the language worker: the members a binding path can continue with, or why there are none.</summary>
public sealed partial class EditorViewModel
{
    /// <summary>
    /// What XAML completion offers in <paramref name="text"/> at <paramref name="position"/>: this document with one attribute's value replaced by a
    /// binding whose path ends there, so the worker resolves the binding's source as it does while typing. Not available, with the reason in
    /// Status, when the worker is not running, has no project for this file, or the document changed meanwhile.
    /// </summary>
    public async Task<(bool Available, IReadOnlyList<CompletionEntry> Items, string? Status)> BindingBuilderMembersAsync(string text, int position, CancellationToken token)
    {
        if (!IsXaml || _disposed) return (false, [], null);
        if (!_workspace.IsConnected) return (false, [], "The language worker is not running.");
        if (_xamlContextUnavailable is { } reason) return (false, [], reason);
        long version = State.Version, revision = XamlContextRevision;
        var resources = CaptureResources();
        // The worker refuses a text for this file that differs from its open-buffer snapshot, and the query's text replaces one attribute's
        // value, so it goes without this file's own snapshot. The generation still tells a stale answer.
        var path = System.IO.Path.GetFullPath(State.Path);
        var overlays = resources.Overlays.Where(overlay => !System.IO.Path.GetFullPath(overlay.Path).Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray();
        var result = await _workspace.GetXamlCompletionsAsync(new(State.Path, text, Math.Clamp(position, 0, text.Length), version, XamlProjectPath, overlays), token);
        if (!IsCurrentAnalysis(version, revision, resources.Generation, token)) return (false, [], "The file changed while its types were read.");
        return (result.Available, result.Completion?.Items ?? [], result.Status);
    }
}
