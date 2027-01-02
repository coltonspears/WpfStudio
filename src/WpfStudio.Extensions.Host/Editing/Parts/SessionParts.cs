using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.Editor.Commanding;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Editing.Buffers;
using WpfStudio.Extensions.Host.Editing.Defaults;
using WpfStudio.Extensions.Host.Editing.Languages;
using WpfStudio.Extensions.Host.Editing.Views;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Editing.Parts;

/// <summary>
/// What it takes to let extensions into an editor.
/// </summary>
[Export]
internal sealed class SessionParts
{
    /// <summary>
    /// What the view itself needs.
    /// </summary>
    [Import]
    public required ViewParts View { get; init; }

    /// <summary>
    /// The parts of extensions.
    /// </summary>
    [Import]
    public required ViewGuests Guests { get; init; }

    /// <summary>
    /// The texts of open files.
    /// </summary>
    [Import]
    public required OpenTexts Texts { get; init; }

    /// <summary>
    /// The kinds of files.
    /// </summary>
    [Import]
    public required TextKinds Kinds { get; init; }

    /// <summary>
    /// Says how far lines are indented.
    /// </summary>
    [Import]
    public required SmartIndents Indents { get; init; }

    /// <summary>
    /// The newer command handlers.
    /// </summary>
    [Import]
    public required IEditorCommandHandlerServiceFactory Handlers { get; init; }

    /// <summary>
    /// What extensions know about code.
    /// </summary>
    [Import]
    public required LanguageParts Languages { get; init; }

    /// <summary>
    /// Runs commands that aren't about the editor.
    /// </summary>
    [Import]
    public required CommandRouter Router { get; init; }

    /// <summary>
    /// The extensions that want to see commands before anyone else.
    /// </summary>
    [Import]
    public required PriorityCommands Priority { get; init; }

    /// <summary>
    /// The open files in their older form.
    /// </summary>
    [Import]
    public required IRunningDocuments Documents { get; init; }
}
