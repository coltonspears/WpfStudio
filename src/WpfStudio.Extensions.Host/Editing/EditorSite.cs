using System.Windows.Controls;
using ICSharpCode.AvalonEdit;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Editing;

/// <summary>
/// An editor that extensions may have something to do with.
/// </summary>
/// <param name="Editor">The editor.</param>
/// <param name="Document">The file that it shows.</param>
/// <param name="Surroundings">The panel around it, whose last child it is. What extensions put at its edges goes there.</param>
public sealed record EditorSite(TextEditor Editor, IIdeDocument Document, DockPanel? Surroundings)
{
    /// <summary>
    /// What the editor and its surroundings are in, if an extension has made the editor. Null for the editors of the window.
    /// </summary>
    public Control? Frame { get; init; }
}
