using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.Services;

/// <summary>One immutable set of user-open XAML buffers and its resource invalidation generation.</summary>
public sealed record XamlResourceSnapshot(long Generation, IReadOnlyList<XamlDocumentOverlay> Overlays);

public sealed partial class XamlResourceContext
{
    private readonly object _gate = new();
    private XamlResourceSnapshot _snapshot = new(0, []);
    public event EventHandler? Changed;

    public XamlResourceSnapshot Capture()
    {
        lock (_gate) return _snapshot;
    }

    public bool IsCurrent(long generation)
    {
        lock (_gate) return _snapshot.Generation == generation;
    }

    // Called on the document-owning dispatcher. Cached DocumentStore entries
    // are deliberately excluded: only editors the user has open are overlays.
    /// <param name="edited">The one document whose text changed. A page can be edited without changing what other files find: see <see cref="IsPage"/>.</param>
    public void SetOpenDocuments(IEnumerable<DocumentState> documents, DocumentState? edited = null)
    {
        var overlays = Array.AsReadOnly(documents.Where(document => document.Extension == ".xaml")
            .Select(document => new XamlDocumentOverlay(document.Path, document.Content, document.Version)).ToArray());
        bool concernsOthers;
        lock (_gate)
        {
            var before = edited is null ? null : _snapshot.Overlays.FirstOrDefault(overlay => overlay.Path == edited.Path);
            concernsOthers = edited is null || before is null || !IsPage(before.Text) || !IsPage(edited.Content);
            _snapshot = new(_snapshot.Generation + (concernsOthers ? 1 : 0), overlays);
        }
        if (concernsOthers) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// True for the markup of a window, page or control. The analysis of another file reads the application and the dictionaries it
    /// merges, but never such a file, so typing in one tab leaves the results of the others standing. Anything else, a root element
    /// with a name of its own included, may be the application or a dictionary.
    /// </summary>
    internal static bool IsPage(string text)
    {
        var root = RootName().Match(text).Groups["name"].ValueSpan;
        return root.EndsWith("Window", StringComparison.Ordinal) || root.EndsWith("Page", StringComparison.Ordinal) || root.EndsWith("Control", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\A\s*(?:<\?.*?\?>\s*|<!--.*?-->\s*)*<(?:[\w.-]+:)?(?<name>\w+)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex RootName();

    // Watchers can invalidate from a worker thread without reading UI collections.
    public void Invalidate()
    {
        lock (_gate) _snapshot = _snapshot with { Generation = _snapshot.Generation + 1 };
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
