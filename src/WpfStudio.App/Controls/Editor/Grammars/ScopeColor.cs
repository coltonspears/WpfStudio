using ICSharpCode.AvalonEdit.Highlighting;

namespace WpfStudio.App.Controls.Editor.Grammars;

/// <summary>
/// The color of what grammars give a name.
/// </summary>
/// <param name="Scope">The start of the name, such as "comment".</param>
/// <param name="Color">The color. Null for that of plain text.</param>
internal sealed record ScopeColor(string Scope, HighlightingColor? Color)
{
    /// <summary>
    /// Whether it is for a name.
    /// </summary>
    /// <param name="name">The name.</param>
    public bool Fits(string name) => name.StartsWith(Scope, StringComparison.Ordinal) && (name.Length == Scope.Length || name[Scope.Length] == '.');
}
