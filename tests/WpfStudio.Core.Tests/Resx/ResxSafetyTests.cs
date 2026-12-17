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
}
