using Microsoft.VisualStudio.Imaging;
using WpfStudio.App.Controls;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The icons of WpfStudio that stand for Visual Studio's pictures.
/// </summary>
public sealed class ExtensionIconTests
{
    // Many names say nothing that an icon of WpfStudio fits. Those show without one, and no others.
    [Fact]
    public void EveryIconThatANameLeadsToExists()
    {
        var icons = KnownImages.Names
            .Select(name => KnownImages.GlyphOf(name))
            .Where(icon => icon.Length > 0)
            .Distinct()
            .ToList();

        Assert.NotEmpty(icons);
        Assert.DoesNotContain(icons, icon => !Glyph.Exists(icon));
    }
}
