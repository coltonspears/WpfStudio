using WpfStudio.Core.Documents;

namespace WpfStudio.App.Features.Documents;

/// <summary>
/// Watches the text of the open documents for what is tied to a line, such as bookmarks and breakpoints: each change is told with
/// the text before and after it. A document closed with unsaved edits counts as changed back to what is saved.
/// </summary>
public sealed class OpenTextFollower
{
    // Holding the string the document already holds costs nothing.
    private readonly Dictionary<DocumentState, string> _texts = [];

    /// <summary>A document's text changed: the document, its text before, and its text now.</summary>
    public event Action<DocumentState, string, string>? Changed;

    /// <summary>A document was opened.</summary>
    public event Action<DocumentState>? Opened;

    /// <summary>Takes the documents that are open now.</summary>
    public void Update(IEnumerable<DocumentState> documents)
    {
        var open = documents.ToHashSet();
        foreach (var gone in _texts.Keys.Where(state => !open.Contains(state)).ToArray())
        {
            gone.ContentChanged -= TextChanged;
            _texts.Remove(gone, out var last);
            if (last is not null && !gone.LastSavedText.Equals(last, StringComparison.Ordinal)) Changed?.Invoke(gone, last, gone.LastSavedText);
        }
        foreach (var state in open)
        {
            if (!_texts.TryAdd(state, state.Content)) continue;
            state.ContentChanged += TextChanged;
            Opened?.Invoke(state);
        }
    }

    private void TextChanged(object? sender, EventArgs args)
    {
        if (sender is not DocumentState state || !_texts.TryGetValue(state, out var before)) return;
        var after = state.Content;
        _texts[state] = after;
        Changed?.Invoke(state, before, after);
    }
}
