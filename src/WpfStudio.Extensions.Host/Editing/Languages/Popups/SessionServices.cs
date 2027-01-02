using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Languages.Popups;

/// <summary>
/// What the lists take that extensions open themselves.
/// </summary>
[Export]
internal sealed class SessionServices
{
    /// <summary>
    /// The parts of extensions that know languages.
    /// </summary>
    [Import]
    public required LanguageGuests Languages { get; init; }

    /// <summary>
    /// The lists that are open in each editor.
    /// </summary>
    [Import]
    public required IIntellisenseSessionStackMapService Stacks { get; init; }

    /// <summary>
    /// Keeps failures of extensions with them.
    /// </summary>
    [Import]
    public required IGuardedOperations Guard { get; init; }
}
