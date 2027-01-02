using WpfStudio.Bridge.Code;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensibility.Languages.Signatures;

namespace WpfStudio.App.Features.Extensions.Languages;

/// <summary>
/// Everybody who knows something about code on behalf of extensions.
/// </summary>
/// <param name="Completions">Who knows what could be typed.</param>
/// <param name="Hovers">Who knows what to say about the code under the pointer.</param>
/// <param name="Signatures">Who knows the parameters of calls.</param>
/// <param name="Actions">Who knows how code could be changed.</param>
/// <param name="Regions">Who knows what can be folded.</param>
/// <param name="Navigation">Who knows where symbols are declared and used.</param>
/// <param name="Rewrites">Who knows how to lay out code and rename symbols.</param>
/// <param name="Commands">Who does commands in an own way.</param>
/// <param name="Lenses">Those that say something above declarations.</param>
/// <param name="Suggesters">Who knows how a line goes on.</param>
public sealed record CodeHelpers(
    IEnumerable<ICompletionHelper> Completions,
    IEnumerable<IHoverHelper> Hovers,
    IEnumerable<ISignatureHelper> Signatures,
    IEnumerable<IActionHelper> Actions,
    IEnumerable<IRegionHelper> Regions,
    IEnumerable<INavigationHelper> Navigation,
    IEnumerable<IRewriteHelper> Rewrites,
    IEnumerable<ICommandHelper> Commands,
    IEnumerable<ILensHelper> Lenses,
    IEnumerable<ILineSuggester> Suggesters)
{
    /// <summary>
    /// Nobody.
    /// </summary>
    public static CodeHelpers None { get; } = new([], [], [], [], [], [], [], [], [], []);
}
