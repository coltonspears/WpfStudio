using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Analysis;

/// <summary>
/// XAML that an extension keeps as text, which no compiler has turned into code.
/// </summary>
public sealed class PlainXamlTests
{
    [Fact]
    public void ReadFindsWhatATextInCodeNames()
    {
        var uses = Read("""
            public static class View
            {
                public const string Xaml = "<Grid xmlns:vs='clr-namespace:Sample.Look;assembly=Sample.Theme'><vs:Glow /><Border Background='{DynamicResource {x:Static vs:Colors.Edge}}' /></Grid>";
                public static string Text() => Xaml;
            }
            """);

        Assert.Equal(
            [new ApiUse("Sample.Theme", "Sample.Look.Glow", "", "", ApiUseKind.Type), new ApiUse("Sample.Theme", "Sample.Look.Colors", "Edge", "", ApiUseKind.Name)],
            uses);
    }

    [Fact]
    public void ReadFindsAPrefixThatAnotherTextDeclares()
    {
        var uses = Read("""
            public static class View
            {
                public static string Head() => "<Grid xmlns:vs='clr-namespace:Sample.Look;assembly=Sample.Theme'>";
                public static string Body() => "<Border Background='{x:Static vs:Colors.Edge}' /></Grid>";
            }
            """);

        Assert.Equal([new ApiUse("Sample.Theme", "Sample.Look.Colors", "Edge", "", ApiUseKind.Name)], uses);
    }

    [Fact]
    public void ReadLeavesOutAPrefixThatNobodyDeclares() => Assert.Empty(Read("""
        public static class View
        {
            public static string Body() => "<Border Background='{x:Static vs:Colors.Edge}' />";
        }
        """));

    private static IReadOnlyList<ApiUse> Read(string source)
    {
        var library = ApiUseReader.Read(SampleExtension.Compile("View", source)) ?? throw new InvalidOperationException("The sample isn't a library.");

        return [.. library.Uses.Where(use => use.Assembly == "Sample.Theme")];
    }
}
