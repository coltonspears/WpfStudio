using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

public sealed class UserSnippetTests
{
    private const string Namespace = "http://schemas.microsoft.com/VisualStudio/2005/CodeSnippet";

    [Fact]
    public void VisualStudioSnippetBecomesFieldsMirrorsAndMarkers()
    {
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <CodeSnippets xmlns="{Namespace}">
              <CodeSnippet Format="1.0.0">
                <Header>
                  <Title>Property with a field</Title>
                  <Shortcut>propf</Shortcut>
                  <Description>A property and its field</Description>
                  <SnippetTypes><SnippetType>Expansion</SnippetType></SnippetTypes>
                </Header>
                <Snippet>
                  <Declarations>
                    <Literal><ID>type</ID><ToolTip>The type</ToolTip><Default>int</Default></Literal>
                    <Literal><ID>field</ID><Default>my$Field</Default></Literal>
                    <Literal Editable="false"><ID>fixed</ID><Default>Fixed</Default></Literal>
                    <Literal><ID>owner</ID><Function>ClassName()</Function><Default>Owner</Default></Literal>
                    <Object><ID>value</ID><Type>System.Object</Type><Default>null</Default></Object>
                  </Declarations>
                  <Code Language="csharp"><![CDATA[private $type$ $field$ = $value$; // $fixed$ $owner$ $$ $unknown$
            public $type$ Value => $field$;$end$]]></Code>
                  <Imports><Import><Namespace>System</Namespace></Import></Imports>
                </Snippet>
              </CodeSnippet>
            </CodeSnippets>
            """;
        var result = VsSnippetReader.Read(xml, SnippetSource.Personal, "Mine.snippet");
        Assert.Empty(result.Problems);
        var snippet = Assert.Single(result.Snippets);
        Assert.Equal(("propf", "Property with a field", ".cs", "A property and its field"), (snippet.Shortcut, snippet.Title, snippet.Extension, snippet.Description));
        Assert.True(snippet.IsExpansion);
        Assert.False(snippet.IsSurround);
        Assert.Equal(SnippetSource.Personal, snippet.Source);
        Assert.Equal("personal", snippet.OriginLabel);
        Assert.Equal("private $type=int$ $field=myField$ = $value=null$; // Fixed $classname$ $$ $$unknown$$\npublic $type$ Value => $field$;$end$", snippet.Body);
        var parts = SnippetCatalog.Parse(snippet.Body);
        Assert.Contains(new SnippetField("type", "int"), parts);
        Assert.Contains(new SnippetMirror("type"), parts);
        Assert.Single(parts.OfType<SnippetCaret>());
        Assert.Equal("private int myField = null; // Fixed MyClass $ $unknown$\npublic int Value => myField;", Render(snippet.Body));
    }

    [Fact]
    public void SurroundsWithAndOtherDelimitersAndXmlLanguage()
    {
        var xml = $"""
            <CodeSnippets xmlns="{Namespace}">
              <CodeSnippet>
                <Header><Title>Border</Title><Shortcut>bord</Shortcut>
                  <SnippetTypes><SnippetType>SurroundsWith</SnippetType></SnippetTypes></Header>
                <Snippet>
                  <Declarations><Literal><ID>pad</ID><Default>4</Default></Literal></Declarations>
                  <Code Language="XML" Delimiter="%"><![CDATA[<Border Padding="%pad%" Tag="$x">%selected%%end%</Border> %%]]></Code>
                </Snippet>
              </CodeSnippet>
              <CodeSnippet>
                <Header><Title>Both</Title><Shortcut>both</Shortcut>
                  <SnippetTypes><SnippetType>Expansion</SnippetType><SnippetType>SurroundsWith</SnippetType></SnippetTypes></Header>
                <Snippet><Code Language="csharp">{"{"} $selected$ {"}"}</Code></Snippet>
              </CodeSnippet>
            </CodeSnippets>
            """;
        var result = VsSnippetReader.Read(xml, SnippetSource.Repository, "Wrap.snippet");
        Assert.Empty(result.Problems);
        var border = result.Snippets[0];
        Assert.Equal(".xaml", border.Extension);
        Assert.False(border.IsExpansion);
        Assert.True(border.IsSurround);
        Assert.Equal("<Border Padding=\"$pad=4$\" Tag=\"$$x\">$selected$$end$</Border> %", border.Body);
        Assert.True(result.Snippets[1] is { IsExpansion: true, IsSurround: true, Extension: ".cs" });
    }

    [Theory]
    [InlineData("<CodeSnippets><CodeSnippet>", "not valid XML")]
    [InlineData("<!DOCTYPE x [<!ENTITY a \"aaaa\">]><CodeSnippets />", "not valid XML")]
    [InlineData("<Snippets />", "the root element is <Snippets>")]
    [InlineData("<CodeSnippets />", "no <CodeSnippet> element")]
    public void BadFilesGiveNoSnippetsAndSayWhy(string xml, string reason)
    {
        var result = VsSnippetReader.Read(xml, SnippetSource.Personal, "Bad.snippet");
        Assert.Empty(result.Snippets);
        Assert.Contains(reason, Assert.Single(result.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void UnsupportedSnippetsInAFileAreSkippedOneByOne()
    {
        const string xml = """
            <CodeSnippets>
              <CodeSnippet><Header><Title>Vb</Title><Shortcut>vb</Shortcut></Header><Snippet><Code Language="VB">x</Code></Snippet></CodeSnippet>
              <CodeSnippet><Header><Title>NoCode</Title></Header><Snippet /></CodeSnippet>
              <CodeSnippet><Header><Title>Refactor</Title><SnippetTypes><SnippetType>Refactoring</SnippetType></SnippetTypes></Header><Snippet><Code Language="csharp">x</Code></Snippet></CodeSnippet>
              <CodeSnippet><Header><Title>Wraps nothing</Title><SnippetTypes><SnippetType>SurroundsWith</SnippetType></SnippetTypes></Header><Snippet><Code Language="csharp">x</Code></Snippet></CodeSnippet>
              <CodeSnippet><Header><Title>Good</Title><Shortcut>good</Shortcut></Header><Snippet><Code Language="csharp">good$end$</Code></Snippet></CodeSnippet>
            </CodeSnippets>
            """;
        var result = VsSnippetReader.Read(xml, SnippetSource.Personal, "Mixed.snippet");
        Assert.Equal("good", Assert.Single(result.Snippets).Shortcut);
        Assert.Equal(4, result.Problems.Count);
        Assert.Contains("'VB' is not supported", result.Problems[0], StringComparison.Ordinal);
        Assert.Contains("no <Code>", result.Problems[1], StringComparison.Ordinal);
        Assert.Contains("Refactoring", result.Problems[2], StringComparison.Ordinal);
        Assert.Contains("no $selected$", result.Problems[3], StringComparison.Ordinal);
    }

    [Fact]
    public void JsonSnippetsMirrorTheCatalog()
    {
        const string json = """
            // Team snippets
            { "snippets": [
              { "shortcut": "vm", "title": "View model", "language": "csharp", "body": ["public sealed partial class $Name=Main$ViewModel : ObservableObject", "{", "    $end$", "}"] },
              { "title": "Card", "language": "xaml", "body": "<Border Style=\"{StaticResource Card}\">\n    $selected$$end$\n</Border>", "surroundsWith": true, "expansion": false },
              { "shortcut": "x", "language": "python", "body": "x" },
              { "shortcut": "y", "language": "csharp" },
            ] }
            """;
        var result = UserSnippets.ReadJson(json, SnippetSource.Repository, "team.json");
        Assert.Equal(2, result.Snippets.Count);
        Assert.Equal("public sealed partial class $Name=Main$ViewModel : ObservableObject\n{\n    $end$\n}", result.Snippets[0].Body);
        Assert.True(result.Snippets[1] is { Title: "Card", Extension: ".xaml", IsExpansion: false, IsSurround: true, Shortcut: "" });
        Assert.Equal(2, result.Problems.Count);
        Assert.Contains("not valid JSON", Assert.Single(UserSnippets.ReadJson("{", SnippetSource.Personal, "bad.json").Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void RepositoryOverridesPersonalWhichOverridesBuiltIn()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio.Snippets." + Guid.NewGuid().ToString("N"));
        try
        {
            var repository = Path.Combine(root, "repo", ".wpfstudio", "snippets");
            var personal = Path.Combine(root, "data", "snippets");
            Directory.CreateDirectory(Path.Combine(repository, "sub dir"));
            Directory.CreateDirectory(personal);
            File.WriteAllText(Path.Combine(repository, "sub dir", "prop.snippet"), Snippet("prop", "Team property", "public $T=int$ P { get; init; }$end$"));
            File.WriteAllText(Path.Combine(personal, "a.snippet"), Snippet("prop", "My property", "x") + "\n");
            File.WriteAllText(Path.Combine(personal, "b.snippet"), Snippet("ctor", "My constructor", "public $classname$() { }$end$"));
            File.WriteAllText(Path.Combine(personal, "c.json"), """[{ "shortcut": "ctor", "language": "csharp", "body": "again" }]""");
            File.WriteAllText(Path.Combine(personal, "broken.snippet"), "<CodeSnippets>");
            File.WriteAllText(Path.Combine(personal, "notes.txt"), "ignored");

            var load = UserSnippets.Load([new(personal, SnippetSource.Personal), new(repository, SnippetSource.Repository), new(Path.Combine(root, "missing"), SnippetSource.Personal)]);
            Assert.Equal(5, load.Files);
            Assert.Equal(["Team property", "My constructor"], load.Snippets.Select(snippet => snippet.Title));
            Assert.Equal(Path.Combine("sub dir", "prop.snippet"), load.Snippets[0].File);
            Assert.Equal(2, load.Problems.Count);
            Assert.Contains(load.Problems, problem => problem.StartsWith("Snippets: skipped " + Path.Combine(personal, "broken.snippet") + ": not valid XML", StringComparison.Ordinal));
            Assert.Contains(load.Problems, problem => problem.Contains("c.json, skipped 'ctor': b.snippet already has a C# snippet", StringComparison.Ordinal));

            var merged = UserSnippets.Merge(SnippetCatalog.All, load.Snippets);
            Assert.Equal("Team property", merged.First(snippet => snippet.Shortcut == "prop").Title);
            Assert.Single(merged, snippet => snippet.Shortcut == "prop" && snippet.Extension == ".cs");
            Assert.Single(merged, snippet => snippet.Shortcut == "ctor" && snippet.Extension == ".cs");
            Assert.Contains(merged, snippet => snippet.Shortcut == "obsprop");
            Assert.Same(SnippetCatalog.All, UserSnippets.Merge(SnippetCatalog.All, []));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TheCatalogOffersUserSnippetsAndOnlyExpansionsByShortcut()
    {
        var previous = SnippetCatalog.User;
        try
        {
            SnippetCatalog.User =
            [
                new CodeSnippet("zzmine", "Mine", ".cs", "mine$end$") { Source = SnippetSource.Personal },
                new CodeSnippet("zzwrap", "Wrap", ".cs", "{ $selected$ }") { Source = SnippetSource.Personal, IsExpansion = false, IsSurround = true },
            ];
            Assert.Equal("Mine", SnippetCatalog.Find("zzmine", ".cs")?.Title);
            Assert.Null(SnippetCatalog.Find("zzwrap", ".cs"));
            Assert.Null(SnippetCatalog.Find("", ".cs"));
            Assert.Equal("Wrap", Assert.Single(SnippetCatalog.SurroundsFor(".cs")).Title);
            Assert.NotNull(SnippetCatalog.Find("obsprop", ".cs"));
        }
        finally
        {
            SnippetCatalog.User = previous;
        }
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void SurroundIndentsTheSelectedLinesWithSpaces(string newLine)
    {
        var text = string.Join(newLine, "class C", "{", "    void M()", "    {", "        Call();", "", "            Nested();", "    }", "}");
        var start = text.IndexOf("Call", StringComparison.Ordinal);
        var end = text.IndexOf("Nested();", StringComparison.Ordinal) + 3; // part of the last line is enough
        var edit = SnippetSurround.Wrap(text, start, end - start, Template("if"), "    ")!;
        Assert.Equal(text.IndexOf("        Call", StringComparison.Ordinal), edit.Start);
        var expected = string.Join(newLine, "        if (true)", "        {", "            Call();", "", "                Nested();", "        }");
        Assert.Equal(expected, Render(edit.Body));
        Assert.Equal(string.Join(newLine, "class C", "{", "    void M()", "    {", expected, "    }", "}"), Apply(text, edit));
        Assert.Equal(new SnippetField("condition", "true"), SnippetCatalog.Parse(edit.Body).OfType<SnippetField>().First());
    }

    [Fact]
    public void SurroundUsesTabsAndKeepsRelativeIndentation()
    {
        const string text = "{\n\t\tfirst();\n\t\t\tsecond();\n\t\t  third();\n}";
        var start = text.IndexOf("\t\tfirst", StringComparison.Ordinal);
        var end = text.IndexOf("\n}", StringComparison.Ordinal) + 1; // through the line break: the closing brace is not taken
        var edit = SnippetSurround.Wrap(text, start, end - start, Template("tryf"), "\t")!;
        Assert.Equal("{\n\t\ttry\n\t\t{\n\t\t\tfirst();\n\t\t\t\tsecond();\n\t\t\t  third();\n\t\t}\n\t\tfinally\n\t\t{\n\t\t\t\n\t\t}\n}", Apply(text, edit));
    }

    [Fact]
    public void SurroundMeasuresMixedIndentationInColumns()
    {
        // A tab is four columns here, so the first line and the second are at the same level.
        const string text = "\tone();\n    two();\n      three();";
        var edit = SnippetSurround.Wrap(text, 0, text.Length, Template("lock"), "  ")!;
        Assert.Equal("\tlock (_gate)\n\t{\n\t  one();\n\t  two();\n\t    three();\n\t}", Apply(text, edit));
    }

    [Fact]
    public void RegionKeepsTheCodeAtItsLevelAndDollarSignsStayText()
    {
        const string text = "    var s = $\"{a}$$\";\n    M($x$);";
        var edit = SnippetSurround.Wrap(text, 5, 3, Template("#region"), "    ")!;
        Assert.Equal(0, edit.Start);
        Assert.Equal(text.IndexOf('\n'), edit.Length); // only the line the selection touches
        Assert.Equal("    #region Region\n    var s = $\"{a}$$\";\n    #endregion\n    M($x$);", Apply(text, edit));
        Assert.DoesNotContain(SnippetCatalog.Parse(edit.Body).OfType<SnippetField>(), field => field.Name == "x");
    }

    [Fact]
    public void ASnippetWithTheSelectionInsideALineWrapsAroundIt()
    {
        const string text = "<Grid>\r\n  <TextBlock />\r\n  <Button />\r\n</Grid>";
        var start = text.IndexOf("<TextBlock", StringComparison.Ordinal);
        var end = text.IndexOf("<Button />", StringComparison.Ordinal) + "<Button />".Length;
        var edit = SnippetSurround.Wrap(text, start, end - start, "<Border Padding=\"$pad=4$\">$selected$</Border>$end$", "  ")!;
        Assert.Equal("<Grid>\r\n  <Border Padding=\"4\"><TextBlock />\r\n  <Button /></Border>\r\n</Grid>", Apply(text, edit));
    }

    [Fact]
    public void SurroundNeedsTheSelectionMarkerAndSomeText()
    {
        Assert.Null(SnippetSurround.Wrap("x();", 0, 4, "no marker", "    "));
        Assert.Null(SnippetSurround.Wrap("x\n   \ny", 2, 3, Template("if"), "    "));
        Assert.All(SnippetSurround.CSharp, template => Assert.True(template is { IsSurround: true, IsExpansion: false, WrapsSelection: true }, template.Title));
        Assert.All(SnippetSurround.CSharp, template => Assert.Single(SnippetCatalog.Parse(template.Body).OfType<SnippetCaret>()));
        var forLoop = SnippetSurround.Wrap("x();", 0, 0, Template("for"), "    ")!;
        Assert.Equal("for (var i = 0; i < length; i++)\r\n{\r\n    x();\r\n}", Render(forLoop.Body));
    }

    private static string Template(string shortcut) => SnippetSurround.CSharp.Single(template => template.Shortcut == shortcut).Body;

    private static string Apply(string text, SurroundEdit edit) => text[..edit.Start] + Render(edit.Body) + text[(edit.Start + edit.Length)..];

    /// <summary>The text a snippet inserts when every field keeps its default.</summary>
    private static string Render(string body)
    {
        var parts = SnippetCatalog.Resolve(SnippetCatalog.Parse(body), "", 0);
        var fields = parts.OfType<SnippetField>().ToDictionary(field => field.Name, field => field.Default);
        return string.Concat(parts.Select(part => part switch
        {
            SnippetLiteral literal => literal.Text,
            SnippetField field => field.Default,
            SnippetMirror mirror => fields[mirror.Name],
            _ => ""
        }));
    }

    private static string Snippet(string shortcut, string title, string code) =>
        $"<CodeSnippets xmlns=\"{Namespace}\"><CodeSnippet><Header><Title>{title}</Title><Shortcut>{shortcut}</Shortcut></Header>"
        + $"<Snippet><Declarations><Literal><ID>T</ID><Default>int</Default></Literal></Declarations><Code Language=\"csharp\"><![CDATA[{code}]]></Code></Snippet></CodeSnippet></CodeSnippets>";
}
