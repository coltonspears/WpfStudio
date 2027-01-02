using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;

namespace WpfStudio.Extensions.Tests.NewModel;

/// <summary>
/// Pictures of symbols, which WpfStudio's lists draw as they draw their own.
/// </summary>
public sealed class SymbolPictureTests
{
    public static TheoryData<ImageMoniker, string?> Pictures => new()
    {
        { KnownMonikers.Class, "class" },
        { KnownMonikers.MethodPublic, "method" },
        { KnownMonikers.PropertyPrivate, "property" },
        { KnownMonikers.EnumerationItemPublic, "enum member" },
        { KnownMonikers.Save, null },
        { new ImageMoniker { Guid = Guid.NewGuid(), Id = 1 }, null }
    };

    [Theory]
    [MemberData(nameof(Pictures))]
    public void KindOfAPicture(ImageMoniker picture, string? kind) => Assert.Equal(kind, OwnImages.KindOf(picture));

    [Theory]
    [InlineData("ExtensionMethod", "SymbolExtensionMethod")]
    [InlineData("FieldPrivate", "SymbolField")]
    [InlineData("SaveAll", "Save")]
    public void GlyphOfAName(string name, string glyph) => Assert.Equal(glyph, KnownImages.GlyphOf(name));
}
