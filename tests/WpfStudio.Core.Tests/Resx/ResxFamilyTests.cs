using WpfStudio.Core.Resx;

namespace WpfStudio.Core.Tests.Resx;

public sealed class ResxFamilyTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "ResxFamily", "Localization");

    [Fact]
    public void FindsTheCultureFilesBesideTheNeutralFile()
    {
        string[] files = ["Strings.resx", "Strings.fr.resx", "Strings.de-de.resx", "Strings.Designer.resx", "Strings.fr.Old.resx", "Other.fr.resx", "Strings.zz-nope.resx"];
        var family = ResxFamily.Discover(Path.Combine(Folder, "Strings.fr.resx"), files.Select(file => Path.Combine(Folder, file)));
        Assert.Equal(Path.Combine(Folder, "Strings.resx"), family.NeutralPath);
        Assert.Equal(["de-DE", "fr"], family.Cultures.Select(culture => culture.Culture));
        Assert.Equal(Path.Combine(Folder, "Strings.Designer.cs"), family.DesignerPath);
        Assert.Equal(Path.Combine(Folder, "Strings.it.resx"), family.PathFor("it"));
        Assert.Equal("French (fr)", family.Cultures[1].DisplayName);
    }

    [Fact]
    public void ASuffixThatIsNotACultureIsPartOfTheName()
    {
        Assert.Equal((Path.Combine(Folder, "Form1.Designer.resx"), ""), ResxFamily.Split(Path.Combine(Folder, "Form1.Designer.resx")));
        Assert.Equal((Path.Combine(Folder, "Form1.resx"), "pt-BR"), ResxFamily.Split(Path.Combine(Folder, "Form1.pt-br.resx")));
    }

    [Fact]
    public void TheTableListsEveryNameAndMarksMissingTranslations()
    {
        var neutral = ResxFile.Parse("<root><data name=\"A\"><value>a</value></data><data name=\"B\"><value>b</value></data><data name=\"Img\" type=\"System.Drawing.Bitmap, System.Drawing\"><value>x</value></data></root>");
        var french = ResxFile.Parse("<root><data name=\"A\"><value>a-fr</value></data><data name=\"Extra\"><value>e</value></data></root>");
        var german = ResxFile.Parse("<root><data name=\"A\"><value>a-de</value></data><data name=\"B\"><value>b-de</value></data></root>");
        var rows = ResxTable.Build(neutral, [("fr", french), ("de", german)]);
        Assert.Equal(["A", "B", "Img", "Extra"], rows.Select(row => row.Name));
        Assert.False(rows[0].IsMissingTranslation);
        Assert.True(rows[1].IsMissingTranslation);
        Assert.False(rows[2].IsMissingTranslation); // Not a string.
        Assert.Null(rows[3].Neutral);
        Assert.Equal("b-de", rows[1].Translations["de"]);
        Assert.Null(rows[1].Translations["fr"]);
        Assert.True(ResxTable.Matches(rows[1], "B-DE", false));
        Assert.False(ResxTable.Matches(rows[0], "", true));
    }
}

public sealed class ResxNameTests
{
    private static readonly string[] Existing = ["Greeting", "Title"];

    [Theory]
    [InlineData("", "Enter a name.")]
    [InlineData(" Name", "The name cannot start or end with a space.")]
    [InlineData("Greeting", "Greeting is already a resource.")]
    [InlineData("greeting", "Greeting is already a resource; names differing only in case clash in generated code and in case-insensitive lookups.")]
    [InlineData("1st", "The strongly typed class needs a C# identifier: letters, digits and underscores, not starting with a digit.")]
    [InlineData("Save.Button", "The strongly typed class needs a C# identifier: letters, digits and underscores, not starting with a digit.")]
    [InlineData("class", "class is a C# keyword.")]
    [InlineData("Culture", "Culture is a member of the generated class.")]
    [InlineData("Welcome_Text2", null)]
    [InlineData("Größe", null)]
    public void ChecksNewNames(string name, string? reason) => Assert.Equal(reason, ResxNames.Validate(name, Existing, stronglyTyped: true));

    [Fact]
    public void WithoutAGeneratedClassAnyUniqueNameDoes()
    {
        Assert.Null(ResxNames.Validate("Save.Button", Existing, stronglyTyped: false));
        Assert.Null(ResxNames.Validate("Greeting", Existing, stronglyTyped: true, current: "Greeting"));
        Assert.Null(ResxNames.Validate("GREETING", Existing, stronglyTyped: true, current: "Greeting"));
    }

    [Fact]
    public void SuggestsANameFromTheText()
    {
        Assert.Equal("SaveChanges", ResxNames.Suggest("Save changes?", []));
        Assert.Equal("Greeting2", ResxNames.Suggest("greeting", Existing));
        Assert.Equal("_404NotFound", ResxNames.Suggest("404 not found", []));
        Assert.Equal("Text", ResxNames.Suggest("!!!", []));
        Assert.Equal("Greeting_Copy", ResxNames.CopyName("Greeting", Existing));
    }
}

public sealed class StringLiteralLocatorTests
{
    private static int At(string text, string marker) => text.IndexOf(marker, StringComparison.Ordinal) + 1;

    [Fact]
    public void ALiteralWithCarriageReturnsMovesToAResourceWithTheSameValue()
    {
        var text = "class A { string s = \"HELO\\r\\nQUIT\\r\"; }";
        var found = StringLiteralLocator.FindCSharp(text, At(text, "HELO"))!;
        Assert.Equal("HELO\r\nQUIT\r", found.Value);
        var resx = ResxEdits.Add(ResxFile.Parse(ResxFileTests.Sample()), "Handshake", found.Value);
        Assert.Equal(found.Value, ResxFile.Parse(resx).Find("Handshake")!.Value);
    }

    [Fact]
    public void FindsTheStringUnderTheCaret()
    {
        var text = "class A { string s = \"Hello \\\"you\\\"\\n\"; }";
        var found = StringLiteralLocator.FindCSharp(text, At(text, "Hello"))!;
        Assert.True(found.CanMove);
        Assert.Equal("Hello \"you\"\n", found.Value);
        Assert.Equal(text.IndexOf('"'), found.Span.Start);
        Assert.Equal("\"Hello \\\"you\\\"\\n\"", text.Substring(found.Span.Start, found.Span.Length));
    }

    [Fact]
    public void ReadsVerbatimStringsAndSkipsCommentsAndCharacters()
    {
        var text = "// \"not this\"\n/* \"nor this\" */ char q = '\"'; var p = @\"C:\\a \"\"b\"\"\";";
        Assert.Null(StringLiteralLocator.FindCSharp(text, At(text, "not this")));
        Assert.Null(StringLiteralLocator.FindCSharp(text, At(text, "nor this")));
        var found = StringLiteralLocator.FindCSharp(text, At(text, "C:"))!;
        Assert.Equal("C:\\a \"b\"", found.Value);
    }

    [Fact]
    public void DoesNotOfferInterpolatedOrRawStrings()
    {
        var text = "var a = $\"Hi {name} and {(x ? \"y\" : \"z\")}\"; var b = \"\"\"raw\"\"\"; var c = \"after\";";
        Assert.False(StringLiteralLocator.FindCSharp(text, At(text, "Hi "))!.CanMove);
        Assert.False(StringLiteralLocator.FindCSharp(text, At(text, "raw"))!.CanMove);
        Assert.Equal("after", StringLiteralLocator.FindCSharp(text, At(text, "after"))!.Value);
        Assert.Null(StringLiteralLocator.FindCSharp(text, text.IndexOf("var b", StringComparison.Ordinal)));
    }

    [Fact]
    public void FindsPlainXamlAttributeText()
    {
        var text = "<Window xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" x:Class=\"A.B\">\n  <!-- Text=\"no\" -->\n  <Button Content=\"Save &amp; close\" ToolTip=\"{Binding Tip}\" Tag=\"{}{literal}\" />\n</Window>";
        var content = StringLiteralLocator.FindXamlAttribute(text, At(text, "Save"))!;
        Assert.True(content.CanMove);
        Assert.Equal("Save & close", content.Value);
        Assert.Equal("Save &amp; close", text.Substring(content.Span.Start, content.Span.Length));
        Assert.False(StringLiteralLocator.FindXamlAttribute(text, At(text, "{Binding"))!.CanMove);
        Assert.False(StringLiteralLocator.FindXamlAttribute(text, At(text, "A.B"))!.CanMove);
        Assert.Equal("{literal}", StringLiteralLocator.FindXamlAttribute(text, At(text, "{}{literal"))!.Value);
        Assert.Null(StringLiteralLocator.FindXamlAttribute(text, At(text, "no\"")));
    }
}

public sealed class ResourceReferenceRewriterTests
{
    [Fact]
    public void ReplacesTheLiteralAndAddsTheUsing()
    {
        var text = "using System;\nusing System.Linq;\n\nnamespace MyApp.Views;\n\npublic class A { string s = \"Hello\"; }\n";
        int start = text.IndexOf("\"Hello\"", StringComparison.Ordinal);
        var result = ResourceReferenceRewriter.RewriteCSharp(text, new(start, 7), new("MyApp.Localization", "Strings", "MyApp", false), "Hello");
        Assert.Equal("using System;\nusing System.Linq;\nusing MyApp.Localization;\n\nnamespace MyApp.Views;\n\npublic class A { string s = Strings.Hello; }\n", result);
    }

    [Fact]
    public void NeedsNoUsingInsideTheNamespaceOrWhenImported()
    {
        var inside = "namespace MyApp.Localization.Views { class A { string s = \"x\"; } }";
        Assert.Equal("namespace MyApp.Localization.Views { class A { string s = Strings.X; } }",
            ResourceReferenceRewriter.RewriteCSharp(inside, new(inside.IndexOf('"'), 3), new("MyApp.Localization", "Strings", "MyApp", false), "X"));
        var imported = "using MyApp.Localization;\nclass A { string s = \"x\"; }";
        Assert.Equal("using MyApp.Localization;\nclass A { string s = Strings.X; }",
            ResourceReferenceRewriter.RewriteCSharp(imported, new(imported.IndexOf('"'), 3), new("MyApp.Localization", "Strings", "MyApp", false), "X"));
        var none = "// header\nclass A { string s = \"x\"; }";
        Assert.Equal("// header\nusing MyApp.Localization;\n\nclass A { string s = Strings.X; }",
            ResourceReferenceRewriter.RewriteCSharp(none, new(none.IndexOf('"'), 3), new("MyApp.Localization", "Strings", "MyApp", false), "X"));
    }

    [Fact]
    public void QualifiesAClassNamedResources()
    {
        var text = "namespace MyApp.Views { class A : Window { string s = \"x\"; } }";
        Assert.Contains("= Properties.Resources.X;", ResourceReferenceRewriter.RewriteCSharp(text, new(text.IndexOf('"'), 3), new("MyApp.Properties", "Resources", "MyApp", false), "X"));
        var elsewhere = "namespace Other { class A { string s = \"x\"; } }";
        Assert.Contains("= global::MyApp.Properties.Resources.X;", ResourceReferenceRewriter.RewriteCSharp(elsewhere, new(elsewhere.IndexOf('"'), 3), new("MyApp.Properties", "Resources", "MyApp", false), "X"));
    }

    [Fact]
    public void WritesXStaticAndDeclaresTheNamespace()
    {
        var text = "<Window x:Class=\"MyApp.Main\"\n        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <Button Content=\"Save\" />\n</Window>";
        int start = text.IndexOf("Save", StringComparison.Ordinal);
        var result = ResourceReferenceRewriter.RewriteXaml(text, new(start, 4), new("MyApp.Localization", "Strings", "MyApp", true), "Save", "MyApp");
        Assert.Equal("<Window x:Class=\"MyApp.Main\"\n        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n        xmlns:p=\"clr-namespace:MyApp.Localization\">\n  <Button Content=\"{x:Static p:Strings.Save}\" />\n</Window>", result);
        // A second move reuses the declaration; another assembly names itself.
        int again = result.IndexOf("<Button", StringComparison.Ordinal);
        var withTitle = result.Insert(again, "<Label Content=\"Hi\" />");
        int hi = withTitle.IndexOf("Hi", StringComparison.Ordinal);
        Assert.Contains("<Label Content=\"{x:Static p:Strings.Hi}\" />", ResourceReferenceRewriter.RewriteXaml(withTitle, new(hi, 2), new("MyApp.Localization", "Strings", "MyApp", true), "Hi", "MyApp"));
        var other = ResourceReferenceRewriter.RewriteXaml(text, new(start, 4), new("Shared.Text", "Strings", "Shared", true), "Save", "MyApp");
        Assert.Contains("xmlns:p=\"clr-namespace:Shared.Text;assembly=Shared\"", other);
    }

    [Fact]
    public void AValueInTheRootTagKeepsTheDeclarationsInPlace()
    {
        var text = "<Window Title=\"Main\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"></Window>";
        int start = text.IndexOf("Main", StringComparison.Ordinal);
        Assert.Equal("<Window Title=\"{x:Static p:Strings.Main}\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:p=\"clr-namespace:A\"></Window>",
            ResourceReferenceRewriter.RewriteXaml(text, new(start, 4), new("A", "Strings", "A", true), "Main", "A"));
    }
}

public sealed class ResxProjectTests
{
    private static readonly string Directory = Path.Combine(Path.GetTempPath(), "ResxProject");
    private static readonly string ProjectPath = Path.Combine(Directory, "MyApp.csproj");

    [Fact]
    public void ReadsTheGeneratorOfTheItem()
    {
        var text = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <RootNamespace>My.App</RootNamespace>\n  </PropertyGroup>\n  <ItemGroup>\n    <EmbeddedResource Update=\"Properties\\Resources.resx\">\n      <Generator>PublicResXFileCodeGenerator</Generator>\n      <CustomToolNamespace>My.Texts</CustomToolNamespace>\n    </EmbeddedResource>\n  </ItemGroup>\n</Project>\n";
        var project = ResxProject.Read(ProjectPath, text, Path.Combine(Directory, "Properties", "Resources.resx"));
        Assert.Equal("My.App", project.RootNamespace);
        Assert.Equal("MyApp", project.AssemblyName);
        Assert.True(project.IsSdkStyle);
        Assert.True(project.Item!.IsPublic);
        Assert.Equal("My.Texts", project.Item.CustomToolNamespace);
        Assert.Null(ResxProject.Read(ProjectPath, text, Path.Combine(Directory, "Other.resx")).Item);
        Assert.Null(project.WithGeneratorItems(text, Path.Combine(Directory, "Properties", "Resources.resx"), true));
    }

    [Fact]
    public void AddsTheItemsVisualStudioAdds()
    {
        var text = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <OutputType>WinExe</OutputType>\r\n  </PropertyGroup>\r\n</Project>\r\n";
        var resx = Path.Combine(Directory, "Localization", "Strings.resx");
        var edited = ResxProject.Read(ProjectPath, text, resx).WithGeneratorItems(text, resx, false);
        Assert.Equal("<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <OutputType>WinExe</OutputType>\r\n  </PropertyGroup>\r\n" +
            "\r\n  <ItemGroup>\r\n    <Compile Update=\"Localization\\Strings.Designer.cs\">\r\n      <DesignTime>True</DesignTime>\r\n      <AutoGen>True</AutoGen>\r\n      <DependentUpon>Strings.resx</DependentUpon>\r\n    </Compile>\r\n" +
            "    <EmbeddedResource Update=\"Localization\\Strings.resx\">\r\n      <Generator>ResXFileCodeGenerator</Generator>\r\n      <LastGenOutput>Strings.Designer.cs</LastGenOutput>\r\n    </EmbeddedResource>\r\n  </ItemGroup>\r\n</Project>\r\n", edited);
        var read = ResxProject.Read(ProjectPath, edited!, resx);
        Assert.Equal("ResXFileCodeGenerator", read.Item!.Generator);
    }

    [Fact]
    public void DescribesTheClassFromTheDesignerFileOrTheProjectItem()
    {
        var resx = Path.Combine(Directory, "Localization", "Strings.resx");
        var project = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup><RootNamespace>My.App</RootNamespace></PropertyGroup>\n  <ItemGroup>\n    <EmbeddedResource Update=\"Localization\\Strings.resx\" Generator=\"PublicResXFileCodeGenerator\" />\n  </ItemGroup>\n</Project>";
        var fromItem = ResxClassInfo.Describe(resx, null, ProjectPath, project);
        Assert.True(fromItem.HasClass);
        Assert.Equal(new ResxClassOptions("My.App.Localization", "Strings", "My.App.Localization.Strings", true), fromItem.Options);
        Assert.Equal("Strongly typed class: Strings.Designer.cs (public My.App.Localization.Strings), updated on save", fromItem.Summary);

        var designer = ResxClassGenerator.Generate([], new("Elsewhere", "Strings", "Elsewhere.Strings", false));
        var fromDesigner = ResxClassInfo.Describe(resx, designer, ProjectPath, project);
        Assert.Equal("Elsewhere", fromDesigner.Options!.Namespace);
        Assert.False(fromDesigner.Options.IsPublic);

        var handWritten = ResxClassInfo.Describe(resx, "namespace X; class Strings { }", ProjectPath, project);
        Assert.False(handWritten.HasClass);
        Assert.Equal("Strongly typed class: none (Strings.Designer.cs exists but was not generated from this file)", handWritten.Summary);
        Assert.Equal("Strongly typed class: none", ResxClassInfo.Describe(resx, null, null, null).Summary);
    }
}
