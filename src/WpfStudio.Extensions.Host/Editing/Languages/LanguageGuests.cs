using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using WpfStudio.Extensions.Host.Editing.Parts;

namespace WpfStudio.Extensions.Host.Editing.Languages;

/// <summary>
/// The parts of extensions that know languages.
/// </summary>
[Export]
internal sealed class LanguageGuests
{
    /// <summary>
    /// What finds entries for the list.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IAsyncCompletionSourceProvider, PartInfo>> Completions { get; init; }

    /// <summary>
    /// What puts entries of the list into the text.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IAsyncCompletionCommitManagerProvider, PartInfo>> Commits { get; init; }

    /// <summary>
    /// What finds entries for lists that extensions open themselves.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<ICompletionSourceProvider, PartInfo>> OlderCompletions { get; init; }

    /// <summary>
    /// What knows the parameters of calls.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<ISignatureHelpSourceProvider, PartInfo>> Signatures { get; init; }

    /// <summary>
    /// What knows corrections of code.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<ISuggestedActionsSourceProvider, PartInfo>> Actions { get; init; }

    /// <summary>
    /// What decides when lists and hover information show.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IIntellisenseControllerProvider, PartInfo>> Controllers { get; init; }

    /// <summary>
    /// What shows lists in a way of its own.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IIntellisensePresenterProvider, PartInfo>> Presenters { get; init; }
}
