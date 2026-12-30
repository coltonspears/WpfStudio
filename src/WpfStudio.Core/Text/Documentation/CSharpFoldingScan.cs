namespace WpfStudio.Core.Text;

/// <summary>
/// What one pass over a C# file finds for the editor to fold or hide.
/// </summary>
/// <param name="Regions">The regions that fold, in the order of the text.</param>
/// <param name="Documentation">Every documentation comment, those of a single line among them, in the order of the text.</param>
public sealed record CSharpFoldingScan(IReadOnlyList<FoldRegion> Regions, IReadOnlyList<DocumentationComment> Documentation);
