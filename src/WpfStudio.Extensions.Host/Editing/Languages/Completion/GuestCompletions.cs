using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.ToolTips;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Completion;

/// <summary>
/// The lists of extensions in each editor.
/// </summary>
[Export]
internal sealed class GuestCompletions
{
    /// <summary>
    /// The parts of extensions that find entries.
    /// </summary>
    [Import]
    public required LanguageGuests Languages { get; init; }

    /// <summary>
    /// Makes parts of extensions for an editor.
    /// </summary>
    [Import]
    public required ViewGuests Guests { get; init; }

    /// <summary>
    /// Draws the descriptions of entries.
    /// </summary>
    [Import]
    public required ElementViews Elements { get; init; }

    /// <summary>
    /// The lists in an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <returns>Null for an editor that isn't one of WpfStudio's.</returns>
    public GuestCompletion? Of(ITextView view) =>
        view is EditorView own ? view.Properties.GetOrCreateSingletonProperty(() => new GuestCompletion(own, this)) : null;
}
