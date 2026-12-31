using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>The element property editor's question to the language worker, for element types only the project's compilation knows.</summary>
public sealed partial class EditorViewModel
{
    /// <summary>
    /// The attribute names XAML completion offers in <paramref name="text"/> at <paramref name="position"/>, with their descriptions; empty when
    /// the worker is not running, has no project for this file, or the document changed meanwhile. <paramref name="text"/> is this document
    /// with the element's start tag reduced to its name and namespace declarations, so completion offers every property, set or not.
    /// </summary>
    public async Task<IReadOnlyList<CompletionEntry>> XamlPropertyGridMembersAsync(string text, int position, CancellationToken token)
    {
        if (!IsXaml || _disposed || !_workspace.IsConnected || _xamlContextUnavailable is not null) return [];
        long version = State.Version, revision = XamlContextRevision;
        var resources = CaptureResources();
        // The worker refuses a text for this file that differs from its open-buffer snapshot, and the query's text cuts one start tag
        // down, so it goes without this file's own snapshot. The generation still tells a stale answer.
        var path = System.IO.Path.GetFullPath(State.Path);
        var overlays = resources.Overlays.Where(overlay => !System.IO.Path.GetFullPath(overlay.Path).Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray();
        var result = await _workspace.GetXamlCompletionsAsync(new(State.Path, text, Math.Clamp(position, 0, text.Length), version, XamlProjectPath, overlays), token);
        return IsCurrentAnalysis(version, revision, resources.Generation, token) && result is { Available: true, Completion: { } completion } ? completion.Items : [];
    }
}
