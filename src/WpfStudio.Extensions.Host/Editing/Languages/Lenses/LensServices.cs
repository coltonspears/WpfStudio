using System.ComponentModel.Composition;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Language.CodeLens.Remoting;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.ToolTips;
using WpfStudio.Extensions.Host.Editing.Views;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lenses;

/// <summary>
/// What it takes to ask extensions about declarations.
/// </summary>
[Export]
internal sealed class LensServices
{
    /// <summary>
    /// The extensions that say something about declarations.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IAsyncCodeLensDataPointProvider, PartInfo>> Providers { get; init; }

    /// <summary>
    /// Finds those for an editor.
    /// </summary>
    [Import]
    public required ViewGuests Guests { get; init; }

    /// <summary>
    /// Draws what they describe.
    /// </summary>
    [Import]
    public required ElementViews Elements { get; init; }

    /// <summary>
    /// Runs their commands.
    /// </summary>
    [Import]
    public required CommandRouter Router { get; init; }

    /// <summary>
    /// Knows which project a file belongs to.
    /// </summary>
    [Import]
    public required IOpenProjects Projects { get; init; }

    /// <summary>
    /// Tells of changes.
    /// </summary>
    [Import]
    public required IMessenger Messenger { get; init; }

    /// <summary>
    /// Keeps failures of extensions with them.
    /// </summary>
    public IGuardedOperations Guard => Guests.Guard;

    /// <summary>
    /// What extensions say about the declarations in an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="path">The file in it.</param>
    public GuestLenses Of(EditorView view, string path) => view.Properties.GetOrCreateSingletonProperty(() => new GuestLenses(view, path, this));
}
