using System.ComponentModel.Composition;
using WpfStudio.Extensions.Host.Editing.Languages.Actions;
using WpfStudio.Extensions.Host.Editing.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.Languages.Hover;
using WpfStudio.Extensions.Host.Editing.Languages.Lenses;
using WpfStudio.Extensions.Host.Editing.Languages.Regions;
using WpfStudio.Extensions.Host.Editing.Languages.Servers;
using WpfStudio.Extensions.Host.Editing.Languages.Braces;

namespace WpfStudio.Extensions.Host.Editing.Languages;

/// <summary>
/// What extensions know about code, by what it is for.
/// </summary>
[Export]
internal sealed class LanguageParts
{
    /// <summary>
    /// What could be typed.
    /// </summary>
    [Import]
    public required GuestCompletions Completions { get; init; }

    /// <summary>
    /// What is said about the text under the pointer.
    /// </summary>
    [Import]
    public required GuestHovers Hovers { get; init; }

    /// <summary>
    /// What could be corrected.
    /// </summary>
    [Import]
    public required GuestActions Actions { get; init; }

    /// <summary>
    /// What it takes to find what can be folded.
    /// </summary>
    [Import]
    public required RegionServices Regions { get; init; }

    /// <summary>
    /// What is said above declarations.
    /// </summary>
    [Import]
    public required LensServices Lenses { get; init; }

    /// <summary>
    /// Where braces are completed.
    /// </summary>
    [Import]
    public required PairedBraces Braces { get; init; }

    /// <summary>
    /// The language servers.
    /// </summary>
    [Import]
    public required LanguageClients Clients { get; init; }
}
