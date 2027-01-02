using System.Reflection;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Imaging;

namespace WpfStudio.Extensions.Tests.NewModel;

/// <summary>
/// The names of pictures, which stand in three places.
/// </summary>
public sealed class PictureNameTests
{
    [Fact]
    public void BothModelsKnowTheSameNames()
    {
        var older = NamesIn(typeof(KnownMonikers));
        var newer = NamesIn(typeof(ImageMoniker.KnownValues));

        Assert.Equal(older, newer);
        Assert.Equal(older, KnownImages.Names.Order(StringComparer.Ordinal));
    }

    private static IReadOnlyList<string> NamesIn(Type type) =>
    [
        .. type
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
    ];
}
