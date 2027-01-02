using System.Windows.Media;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// The picture of a row. Only one of its kinds is set.
/// </summary>
/// <param name="File">A picture that Solution Explorer has for files and folders.</param>
/// <param name="Glyph">Another one of WpfStudio's icons.</param>
/// <param name="Image">A picture that the extension brings.</param>
public sealed record RowPicture(string File = "", string Glyph = "", ImageSource? Image = null);
