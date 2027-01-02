using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// Something that could be typed.
/// </summary>
internal sealed record CompletionEntry
{
    /// <summary>
    /// What the list shows.
    /// </summary>
    public string Label { get; init; } = "";

    /// <summary>
    /// What stands beside it.
    /// </summary>
    public EntryDetails? LabelDetails { get; init; }

    /// <summary>
    /// The number of its kind.
    /// </summary>
    public int Kind { get; init; }

    /// <summary>
    /// Its type or signature.
    /// </summary>
    public string? Detail { get; init; }

    /// <summary>
    /// What it does.
    /// </summary>
    public JToken? Documentation { get; init; }

    /// <summary>
    /// Whether it should be selected at first.
    /// </summary>
    public bool Preselect { get; init; }

    /// <summary>
    /// What decides about its place in the list.
    /// </summary>
    public string? SortText { get; init; }

    /// <summary>
    /// What is compared with the typed text.
    /// </summary>
    public string? FilterText { get; init; }

    /// <summary>
    /// What is put into the text.
    /// </summary>
    public string? InsertText { get; init; }

    /// <summary>
    /// 2 when the text has places to fill in, and 1 or nothing otherwise.
    /// </summary>
    public int InsertTextFormat { get; init; }

    /// <summary>
    /// The exact change.
    /// </summary>
    public EntryEdit? TextEdit { get; init; }

    /// <summary>
    /// Changes in other places, such as another import.
    /// </summary>
    public IReadOnlyList<TextEdit> AdditionalTextEdits { get; init; } = [];

    /// <summary>
    /// The characters that take it.
    /// </summary>
    public IReadOnlyList<string> CommitCharacters { get; init; } = [];
}
