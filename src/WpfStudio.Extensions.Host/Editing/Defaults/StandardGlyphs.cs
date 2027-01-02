using System.ComponentModel.Composition;
using System.Windows.Media;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Language.Intellisense;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// Draws the icons of symbols for extensions that ask for them by group, as older ones do.
/// </summary>
[Export(typeof(IGlyphService))]
internal sealed class StandardGlyphs : IGlyphService
{
    /// <inheritdoc/>
    public ImageSource? GetGlyph(StandardGlyphGroup group, StandardGlyphItem item) => OwnImages.ImageOf(KnownImages.GlyphOf(NameOf(group)));

    /// <summary>
    /// The name that the newer pictures have for a group.
    /// </summary>
    /// <param name="group">The group.</param>
    public static string NameOf(StandardGlyphGroup group) => group switch
    {
        StandardGlyphGroup.GlyphGroupEnum       => "Enumeration",
        StandardGlyphGroup.GlyphGroupEnumMember => "EnumerationItem",
        StandardGlyphGroup.GlyphGroupStruct     => "Structure",
        StandardGlyphGroup.GlyphGroupTypedef    => "TypeDefinition",
        StandardGlyphGroup.GlyphGroupVariable   => "LocalVariable",
        StandardGlyphGroup.GlyphGroupIntrinsic  => "IntellisenseKeyword",
        StandardGlyphGroup.GlyphKeyword         => "IntellisenseKeyword",
        StandardGlyphGroup.GlyphCSharpExpansion => "Snippet",
        StandardGlyphGroup.GlyphOpenFolder      => "FolderOpened",
        StandardGlyphGroup.GlyphClosedFolder    => "FolderClosed",
        _                                       => $"{group}"
            .Replace("GlyphGroup", "", StringComparison.Ordinal)
            .Replace("Glyph", "", StringComparison.Ordinal)
            .Replace("JSharp", "", StringComparison.Ordinal)
    };
}
