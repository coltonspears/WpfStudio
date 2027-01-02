using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.BraceCompletion;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Braces;

/// <summary>
/// Knows where extensions complete braces. WpfStudio does it itself in C# and XAML, and both at once would type them twice.
/// </summary>
[Export]
internal sealed class PairedBraces
{
    private static readonly string[] s_known = ["CSharp", "XAML"];

    /// <summary>
    /// Those that decide what follows a brace.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IBraceCompletionSessionProvider, PartInfo>> Sessions { get; init; }

    /// <summary>
    /// Those that decide in which places there is a second brace.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IBraceCompletionContextProvider, PartInfo>> Contexts { get; init; }

    /// <summary>
    /// Those that only want the usual.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IBraceCompletionDefaultProvider, PartInfo>> Defaults { get; init; }

    /// <summary>
    /// Whether an extension completes braces in an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    public bool AreIn(EditorView view) =>
        !s_known.Any(view.TextBuffer.ContentType.IsOfType)
        && (Sessions.Any(part => part.Metadata.Fits(view)) || Contexts.Any(part => part.Metadata.Fits(view)) || Defaults.Any(part => part.Metadata.Fits(view) && !IsMicrosofts(part.Value)));

    private static bool IsMicrosofts(object part) => part.GetType().Assembly == typeof(ITextBuffer).Assembly;
}
