using System.Xml.Linq;
using WpfStudio.Core.Resx;

namespace WpfStudio.Core.Tests.Resx;

/// <summary>What the editor may write without asking: the generated class, moved text and characters a .resx can hold.</summary>
public sealed class ResxSafetyTests
{
    private static readonly string Directory = Path.Combine(Path.GetTempPath(), "ResxSafety");
    private static readonly string ProjectPath = Path.Combine(Directory, "Shop.csproj");
    private static readonly string ResxPath = Path.Combine(Directory, "Localization", "Strings.resx");
    private const string PlainProject = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup><RootNamespace>Shop</RootNamespace></PropertyGroup>\n</Project>";
    private const string GeneratorProject = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup><RootNamespace>Shop</RootNamespace></PropertyGroup>\n  <ItemGroup>\n    <EmbeddedResource Update=\"Localization\\Strings.resx\" Generator=\"ResXFileCodeGenerator\" />\n  </ItemGroup>\n</Project>";
    private static readonly ResxClassOptions Options = new("Shop.Localization", "Strings", "Shop.Localization.Strings", false);

    private static string Resx(string value) => ResxEdits.SetValue(ResxFile.Parse("<root>\n</root>\n"), "Greeting", value);
    private static string Designer(string resx) => ResxClassGenerator.Generate(ResxFile.Parse(resx).Entries, Options);

    [Fact]
    public void AHandEditedDesignerThatNoGeneratorOwnsIsReviewedBeforeItIsReplaced()
    {
        var before = Resx("Hello");
        var designer = Designer(before).Replace("    }\r\n}", "        internal static string Greeting(object name) => string.Format(Greeting, name);\r\n    }\r\n}");
        var info = ResxClassInfo.Describe(ResxPath, designer, ProjectPath, PlainProject);
        Assert.True(info.HasClass);
        var generated = Designer(Resx("Hi"));
        Assert.Equal(ResxRegeneration.Review, info.RegenerationOnSave(designer, generated, before));
        // Without the previous .resx nothing shows the designer is untouched.
        Assert.Equal(ResxRegeneration.Review, info.RegenerationOnSave(Designer(before), generated, null));
    }

    [Fact]
    public void TheEditorsOwnUntouchedOutputIsRegeneratedQuietly()
    {
        var before = Resx("Hello");
        var designer = Designer(before);
        var info = ResxClassInfo.Describe(ResxPath, designer, ProjectPath, PlainProject);
        Assert.Equal(ResxRegeneration.Silent, info.RegenerationOnSave(designer, Designer(Resx("Hi")), before));
        Assert.Equal(ResxRegeneration.Unchanged, info.RegenerationOnSave(designer, designer, before));
    }

    [Fact]
    public void ADesignerTheProjectsGeneratorOwnsIsRegeneratedQuietly()
    {
        var designer = Designer(Resx("Hello")) + "// touched\r\n";
        var info = ResxClassInfo.Describe(ResxPath, designer, ProjectPath, GeneratorProject);
        Assert.Equal(ResxRegeneration.Silent, info.RegenerationOnSave(designer, Designer(Resx("Hi")), null));
    }

    [Fact]
    public void AnotherGeneratorsOutputIsReviewed()
    {
        var project = GeneratorProject.Replace("ResXFileCodeGenerator", "ResXFileCodeGeneratorEx");
        var designer = Designer(Resx("Hello")) + "// ResXFileCodeGeneratorEx\r\n";
        var info = ResxClassInfo.Describe(ResxPath, designer, ProjectPath, project);
        Assert.Equal(ResxRegeneration.Review, info.RegenerationOnSave(designer, Designer(Resx("Hi")), Resx("Hello")));
    }

    [Fact]
    public void AXamlAttributeIsMovedAsTheParserReadsIt()
    {
        var text = "<TextBlock Text=\"Hello\r\n    world\tA&#10;B\" />";
        var found = StringLiteralLocator.FindXamlAttribute(text, text.IndexOf("Hello", StringComparison.Ordinal))!;
        var parsed = XDocument.Parse(text).Root!.Attribute("Text")!.Value;
        Assert.Equal("Hello     world A\nB", parsed);
        Assert.Equal(parsed, found.Value);
    }

    [Theory]
    [InlineData("\"Bell\\a\"")]
    [InlineData("\"Nul\\0\"")]
    [InlineData("\"Escape\\x1b\"")]
    [InlineData("\"Half \\uD800 pair\"")]
    public void ALiteralWithCharactersXmlCannotHoldIsNotOffered(string literal)
    {
        var text = $"class A {{ string s = {literal}; }}";
        var found = StringLiteralLocator.FindCSharp(text, text.IndexOf('"') + 2)!;
        Assert.False(found.CanMove);
        Assert.Contains("XML", found.NotOffered);
    }

    [Fact]
    public void TextXmlCannotHoldIsRefusedRatherThanWritten()
    {
        var file = ResxFile.Parse(Resx("Hello"));
        Assert.Throws<ArgumentException>(() => ResxEdits.SetValue(file, "Greeting", "Bell\a"));
        Assert.Throws<ArgumentException>(() => ResxEdits.Add(file, "Other", "x", "note\u0001"));
        Assert.NotNull(ResxEdits.InvalidCharacter("a\uFFFE"));
        // Tabs, line breaks and characters outside the basic plane are fine.
        var text = ResxEdits.Add(file, "Fine", "tab\tline\r\nemoji \U0001F600");
        XDocument.Parse(text);
        Assert.Equal("tab\tline\r\nemoji \U0001F600", ResxFile.Parse(text).Find("Fine")!.Value);
    }

    [Fact]
    public void ANewPrefixIsNotOneANestedElementAlreadyUses()
    {
        var xaml = "<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <Grid xmlns:p=\"clr-namespace:Other\">\n    <TextBlock Text=\"Hello\" />\n  </Grid>\n</Window>";
        var start = xaml.IndexOf("Hello", StringComparison.Ordinal);
        var result = ResourceReferenceRewriter.RewriteXaml(xaml, new(start, 5), new("Shop.Localization", "Strings", "Shop", true), "Hello", "Shop");
        Assert.DoesNotContain("{x:Static p:", result);
        Assert.Contains("xmlns:res=\"clr-namespace:Shop.Localization\"", result);
        Assert.Contains("{x:Static res:Strings.Hello}", result);
    }
}
