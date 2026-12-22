using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;
using WpfStudio.Core.Text.ClipboardHistory;
using WpfStudio.Core.Text.PasteAs;

namespace WpfStudio.Core.Tests;

/// <summary>Every Paste as conversion and how pasted text is laid into the document.</summary>
public sealed class PasteAsTests
{
    // Each literal is checked by the C# compiler's own parser: it must parse without errors to exactly the clipboard's text.
    private static string ValueOf(string literal, string indentation = "    ", string newline = "\n")
    {
        var source = "class C" + newline + "{" + newline + indentation + "string s = " + literal + ";" + newline + "}" + newline;
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest));
        Assert.DoesNotContain(tree.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var expression = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single().Initializer!.Value;
        Assert.IsType<LiteralExpressionSyntax>(expression);
        return ((LiteralExpressionSyntax)expression).Token.ValueText;
    }

    public static TheoryData<string> Samples => new()
    {
        "plain",
        "C:\\Users\\me\\file.txt",
        "She said \"hi\"",
        "tab\there and a bell\a and nul\0",
        "line one\nline two\n",
        "{braces} and {{double}} and $\"{x}\"",
        "emoji 😀 and accents é",
        "\"starts and ends with quotes\"",
        "four quotes \"\"\"\" inside",
        "  leading and trailing spaces  ",
        "\n\nblank lines first",
        "separator\u2028here\u0085and\u2029there",
        "\u0001control\u001f",
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void ARegularLiteralHoldsExactlyTheText(string text) => Assert.Equal(text, ValueOf(PasteAsCSharpString.Regular(text)));

    [Theory]
    [MemberData(nameof(Samples))]
    public void AVerbatimLiteralHoldsExactlyTheText(string text) => Assert.Equal(text, ValueOf(PasteAsCSharpString.Verbatim(text)));

    [Theory]
    [MemberData(nameof(Samples))]
    public void ARawLiteralHoldsExactlyTheText(string text)
    {
        var literal = PasteAsCSharpString.Raw(text, "    ", "\n");
        Assert.Equal(text.Replace("\r\n", "\n", StringComparison.Ordinal), ValueOf(literal));
    }

    [Fact]
    public void ARawLiteralWithWindowsLineEndingsAndTabIndentationStillParses()
    {
        var literal = PasteAsCSharpString.Raw("first\r\n  second\r\n", "\t", "\r\n");
        Assert.Equal("first\r\n  second\r\n", ValueOf(literal, "\t", "\r\n"));
    }

    [Fact]
    public void TheRegularLiteralEscapesWhatMustBeEscaped()
    {
        Assert.Equal("\"a\\\\b\\\"c\\r\\n\\t\"", PasteAsCSharpString.Regular("a\\b\"c\r\n\t"));
        Assert.Equal("\"\\u2028\"", PasteAsCSharpString.Regular("\u2028"));
        Assert.Equal("\"\\uD800\"", PasteAsCSharpString.Regular("\uD800")); // Half of a surrogate pair.
    }

    [Fact]
    public void TheVerbatimLiteralOnlyDoublesQuotes() => Assert.Equal("@\"C:\\x \"\"y\"\"\"", PasteAsCSharpString.Verbatim("C:\\x \"y\""));

    [Fact]
    public void ARawLiteralUsesOneQuoteMoreThanTheLongestRunAndAtLeastThree()
    {
        Assert.Equal("\"\"\"no quotes\"\"\"", PasteAsCSharpString.Raw("no quotes", "", "\n"));
        Assert.Equal("\"\"\"\"\"a \"\"\"\" b\"\"\"\"\"", PasteAsCSharpString.Raw("a \"\"\"\" b", "", "\n"));
        Assert.Equal(4, PasteAsCSharpString.LongestRun("x\"\"\"\"y\"", '"'));
    }

    [Fact]
    public void AMultiLineRawLiteralIsIndentedToTheCaretsLine()
    {
        Assert.Equal("\"\"\"\n        first\n\n          second\n        \"\"\"", PasteAsCSharpString.Raw("first\n\n  second", "        ", "\n"));
        // A quote at either end cannot sit next to the delimiter on one line.
        Assert.Equal("\"\"\"\n\"quoted\"\n\"\"\"", PasteAsCSharpString.Raw("\"quoted\"", "", "\n"));
    }

    [Fact]
    public void XmlEscapingCoversTheFiveCharactersAndDropsWhatXmlCannotHold()
    {
        Assert.Equal("a &lt;b&gt; &amp; &quot;c&quot; &apos;d&apos;", PasteAsMarkup.Escape("a <b> & \"c\" 'd'"));
        Assert.Equal("tab\tline\nend", PasteAsMarkup.Escape("tab\tline\nend"));
        Assert.Equal("ab😀", PasteAsMarkup.Escape("a\u0001b\uFFFF😀\uDC00"));
        var parsed = System.Xml.Linq.XElement.Parse("<x a=\"" + PasteAsMarkup.Escape("<&\"'>") + "\">" + PasteAsMarkup.Escape("<&\"'>") + "</x>");
        Assert.Equal("<&\"'>", parsed.Attribute("a")!.Value);
        Assert.Equal("<&\"'>", parsed.Value);
    }

    [Fact]
    public void CSharpCommentsAreLineCommentsIndentedToTheCaret()
    {
        Assert.Equal("// one", PasteAsMarkup.CSharpComment("one\n", "    ", "\n"));
        Assert.Equal("// one\r\n    //\r\n    //   two", PasteAsMarkup.CSharpComment("one\n\n  two", "    ", "\r\n"));
    }

    [Fact]
    public void XmlCommentsAreOneBlockWithDoubleHyphensMadeSafe()
    {
        Assert.Equal("<!-- a - - b -->", PasteAsMarkup.XmlComment("a -- b", "", "\n"));
        Assert.Equal("<!-- - - - -->", PasteAsMarkup.XmlComment("---", "", "\n"));
        var block = PasteAsMarkup.XmlComment("first --\nsecond-", "  ", "\n");
        Assert.Equal("<!--\n  first - -\n  second-\n  -->", block);
        foreach (var sample in new[] { "a--b", "--", "x-", "-", "a\n--\n-", "<!-- nested -->" })
        {
            var comment = PasteAsMarkup.XmlComment(sample, "", "\n");
            var element = System.Xml.Linq.XElement.Parse("<root>" + comment + "</root>"); // Throws when the comment is not well formed.
            Assert.Single(element.Nodes().OfType<System.Xml.Linq.XComment>());
        }
    }

    [Fact]
    public void ConversionsAreOfferedWhereTheyMakeSense()
    {
        Assert.Equal(PasteAsLanguage.CSharp, PasteAsConversion.LanguageOf("A.cs"));
        Assert.Equal(PasteAsLanguage.Xaml, PasteAsConversion.LanguageOf("Main.XAML"));
        Assert.Equal(PasteAsLanguage.Xml, PasteAsConversion.LanguageOf("App.csproj"));
        Assert.Equal(PasteAsLanguage.Other, PasteAsConversion.LanguageOf("notes.md"));
        Assert.True(PasteAsConversion.IsOffered(PasteAsKind.RawString, PasteAsLanguage.CSharp));
        Assert.False(PasteAsConversion.IsOffered(PasteAsKind.RawString, PasteAsLanguage.Xaml));
        Assert.True(PasteAsConversion.IsOffered(PasteAsKind.XmlEscaped, PasteAsLanguage.Xml));
        Assert.False(PasteAsConversion.IsOffered(PasteAsKind.XmlEscaped, PasteAsLanguage.CSharp));
        Assert.True(PasteAsConversion.IsOffered(PasteAsKind.Comment, PasteAsLanguage.Xaml));
        Assert.False(PasteAsConversion.IsOffered(PasteAsKind.Comment, PasteAsLanguage.Other));
        Assert.True(PasteAsConversion.IsOffered(PasteAsKind.Path, PasteAsLanguage.Xaml));
        Assert.False(PasteAsConversion.IsOffered(PasteAsKind.JsonClasses, PasteAsLanguage.Xaml));
        Assert.Equal("Paste as C# raw string works in C# files.", PasteAsConversion.NotOfferedMessage(PasteAsKind.RawString));
        Assert.Equal("// a", PasteAsConversion.Convert(PasteAsKind.Comment, "a", PasteAsLanguage.CSharp, "", "\n"));
        Assert.Equal("<!-- a -->", PasteAsConversion.Convert(PasteAsKind.Comment, "a", PasteAsLanguage.Xaml, "", "\n"));
        Assert.Equal("@\"a\r\nb\"", PasteAsConversion.Convert(PasteAsKind.VerbatimString, "a\nb", PasteAsLanguage.CSharp, "", "\r\n"));
    }

    // ------------------------------------------------------------------ laying text into the document

    [Fact]
    public void TheDocumentsLineEndingAndTheCaretLinesIndentationAreFound()
    {
        Assert.Equal("\r\n", PasteAsInsertion.NewLine("a\r\nb\nc"));
        Assert.Equal("\n", PasteAsInsertion.NewLine("a\nb\r\n"));
        Assert.Equal(Environment.NewLine, PasteAsInsertion.NewLine("one line"));
        Assert.Equal("\t  ", PasteAsInsertion.Indentation("class C\n\t  int x;\n", 12));
        Assert.Equal("", PasteAsInsertion.Indentation("x", 1));
        Assert.Equal("a\r\nb\r\nc\r\n", PasteAsInsertion.NormalizeNewLines("a\nb\rc\r\n", "\r\n"));
        Assert.Equal(["a", "b", "", "c", ""], PasteAsInsertion.SplitLines("a\r\nb\n\rc\n"));
        Assert.Equal("a\n    b\n\n    c", PasteAsInsertion.IndentFollowingLines("a\r\nb\n\nc", "    ", "\n"));
    }

    [Fact]
    public void PlainTextReplacesTheSelectionOrGoesInAtTheCaret()
    {
        var atCaret = PasteAsInsertion.Plain("abc", 0, 0, 1, "XY");
        Assert.Equal("aXYbc", atCaret.ApplyTo("abc"));
        Assert.Equal(3, atCaret.Caret);
        var overSelection = PasteAsInsertion.Plain("hello world", 6, 5, 11, "there");
        Assert.Equal("hello there", overSelection.ApplyTo("hello world"));
        Assert.Equal(11, overSelection.Caret);
        Assert.Single(overSelection.Edits);
        // A stale selection past the end is clamped rather than thrown.
        Assert.Equal("abZ", PasteAsInsertion.Plain("abc", 2, 9, 3, "Z").ApplyTo("abc"));
    }

    [Fact]
    public void ARememberedCopyPastesAsCtrlVWouldHavePastedIt()
    {
        var now = DateTimeOffset.UnixEpoch;
        const string document = "first\nsecond\nthird";
        // Plain text takes the document's line endings.
        var plain = PasteAsInsertion.Paste("a\r\nb", 0, 0, 1, new("x\ny", now))!;
        Assert.Equal("ax\r\ny\r\nb", plain.ApplyTo("a\r\nb"));
        // A whole line goes in above the caret's line, and the caret stays where it was in the text.
        var line = PasteAsInsertion.Paste(document, 0, 0, 9, new("copied\n", now, Shape: ClipboardHistoryShape.WholeLine))!;
        Assert.Equal("first\ncopied\nsecond\nthird", line.ApplyTo(document));
        Assert.Equal(16, line.Caret);
        Assert.Equal('o', line.ApplyTo(document)[line.Caret]);
        // The last line of a document is copied without a line break and still pastes as a line.
        Assert.Equal("first\nthird\nsecond\nthird", PasteAsInsertion.Paste(document, 0, 0, 6, new("third", now, Shape: ClipboardHistoryShape.WholeLine))!.ApplyTo(document));
        // With a selection, a whole line replaces it like any text.
        Assert.Equal("first\ncopied\n\nthird", PasteAsInsertion.Paste(document, 6, 6, 12, new("copied\n", now, Shape: ClipboardHistoryShape.WholeLine))!.ApplyTo(document));
        // A column copy and a selection do not mix.
        Assert.Null(PasteAsInsertion.Paste(document, 0, 3, 3, new("a\nb", now, Shape: ClipboardHistoryShape.Rectangular)));
    }

    [Fact]
    public void AColumnCopyGoesInAtTheCaretsColumnOnSuccessiveLines()
    {
        const string document = "abcdef\nab\nabcdef";
        var plan = PasteAsInsertion.Rectangular(document, 3, "12\n34\n56", 4, "\n");
        Assert.Equal("abc12def\nab 34\nabc56def", plan.ApplyTo(document));
        Assert.Equal("abc12def\nab 34\nabc56".Length, plan.Caret);
        Assert.Equal(3, plan.Edits.Count); // Applied as one change, so one undo step.
    }

    [Fact]
    public void AColumnCopyLongerThanTheDocumentAddsLines()
    {
        const string document = "  x\r\n  y";
        var plan = PasteAsInsertion.Rectangular(document, 2, "1\r\n2\r\n3\r\n", 4, "\r\n");
        Assert.Equal("  1x\r\n  2y\r\n  3", plan.ApplyTo(document));
        Assert.Equal(plan.ApplyTo(document).Length, plan.Caret);
    }

    [Fact]
    public void AColumnCopyPastedAtTheDocumentsEndKeepsItsLinesInOrder()
    {
        // The first line goes in at the very end and the second is added after it: one edit, as the editor applies
        // insertions that share an offset last first.
        var plan = PasteAsInsertion.Rectangular("x", 1, "a\nb", 4, "\n");
        Assert.Equal("xa\n b", plan.ApplyTo("x"));
        Assert.Equal("xa\n b".Length, plan.Caret);
        Assert.Single(plan.Edits);
        var twoLines = PasteAsInsertion.Rectangular("p\nq", 3, "1\n2\n3", 4, "\n");
        Assert.Equal("p\nq1\n 2\n 3", twoLines.ApplyTo("p\nq"));
    }

    [Fact]
    public void UsingsInsideConditionalBlocksAreNeitherCountedNorJoined()
    {
        const string document = "using System;\n#if DEBUG\nusing System.Diagnostics;\nusing System.Text.Json.Serialization;\n#endif\n\nnamespace N;\n";
        var edit = PasteAsInsertion.Usings(document, ["System.Text.Json.Serialization"])!.Value;
        Assert.Equal("using System;\nusing System.Text.Json.Serialization;\n#if DEBUG\nusing System.Diagnostics;\nusing System.Text.Json.Serialization;\n#endif\n\nnamespace N;\n", WhitespaceCleanup.Apply(document, [edit]));
        // With only conditional usings, the new ones go at the top.
        const string onlyConditional = "#if DEBUG\nusing System.Diagnostics;\n#endif\nnamespace N;\n";
        var top = PasteAsInsertion.Usings(onlyConditional, ["System"])!.Value;
        Assert.Equal(0, top.Start);
        // #nullable and #region are not conditional: a using after them still counts.
        Assert.Null(PasteAsInsertion.Usings("#nullable enable\nusing System;\n", ["System"]));
    }

    [Fact]
    public void AColumnCopyCountsTabsByVisualColumn()
    {
        const string document = "\tab\n        cd";
        // The caret after the tab is at visual column 4, which on the second line is after four of its spaces.
        var plan = PasteAsInsertion.Rectangular(document, 1, "X\nY", 4, "\n");
        Assert.Equal("\tXab\n    Y    cd", plan.ApplyTo(document));
    }

    [Fact]
    public void MissingUsingsAreAddedAfterTheLastOneAtTheTop()
    {
        const string document = "// header\nusing System;\nusing System.Text;\n\nnamespace N;\n\nclass C { }\n";
        var edit = PasteAsInsertion.Usings(document, ["System", "System.Text.Json.Serialization", "System.Text.Json.Serialization"])!.Value;
        Assert.Equal("// header\nusing System;\nusing System.Text;\nusing System.Text.Json.Serialization;\n\nnamespace N;\n\nclass C { }\n", WhitespaceCleanup.Apply(document, [edit]));
        Assert.Null(PasteAsInsertion.Usings(document, ["System.Text"]));
    }

    [Fact]
    public void AFileWithoutUsingsGetsThemAtTheTopFollowedByABlankLine()
    {
        var edit = PasteAsInsertion.Usings("namespace N;\r\n", ["System"])!.Value;
        Assert.Equal("using System;\r\n\r\nnamespace N;\r\n", WhitespaceCleanup.Apply("namespace N;\r\n", [edit]));
        var last = PasteAsInsertion.Usings("using A;", ["B"])!.Value;
        Assert.Equal("using A;" + Environment.NewLine + "using B;", WhitespaceCleanup.Apply("using A;", [last]));
    }

    [Fact]
    public void AnEditAtTheTopMovesTheCaretAlong()
    {
        const string document = "using A;\nclass C\n{\n    \n}\n";
        var caret = document.IndexOf("    \n", StringComparison.Ordinal) + 4;
        var plan = PasteAsInsertion.Plain(document, 0, 0, caret, "class D { }");
        var combined = PasteAsInsertion.With(plan, PasteAsInsertion.Usings(document, ["B"])!.Value);
        var result = combined.ApplyTo(document);
        Assert.Equal("using A;\nusing B;\nclass C\n{\n    class D { }\n}\n", result);
        Assert.Equal(result.IndexOf("class D { }", StringComparison.Ordinal) + "class D { }".Length, combined.Caret);
        // Both at the very start: the using comes first, in the same edit.
        var atStart = PasteAsInsertion.With(PasteAsInsertion.Plain("", 0, 0, 0, "class D { }"), new TextReplacement(0, 0, "using B;\n\n"));
        Assert.Equal("using B;\n\nclass D { }", atStart.ApplyTo(""));
        Assert.Equal(atStart.ApplyTo("").Length, atStart.Caret);
    }

    [Fact]
    public void GeneratedCodeLosesItsFileHeader()
    {
        var (code, usings) = PasteAsGeneratedCode.SplitHeader("#nullable enable\r\n\r\nusing System;\r\nusing System.Text.Json.Serialization;\r\n\r\npublic partial class Root\r\n{\r\n}\r\n\r\n");
        Assert.Equal("public partial class Root\n{\n}", code);
        Assert.Equal(["System", "System.Text.Json.Serialization"], usings);
    }

    // ------------------------------------------------------------------ paths

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "PasteAsPaths", "My Solution");
    private static string In(params string[] parts) => Path.Combine([Root, .. parts]);

    private static WorkspaceProject Project(string name, params (string Path, string? Logical)[] files) =>
        new(name, name, In(name, name + ".csproj"), "net10.0-windows", null, true, [.. files.Select(file => new WorkspaceFile(file.Path, Path.GetFileName(file.Path), "Resource", LogicalPath: file.Logical))], AssemblyName: name);

    [Fact]
    public void APathIsReadFromTheClipboardInTheFormsExplorerAndBrowsersUse()
    {
        var path = In("App", "Assets", "logo.png");
        Assert.Equal(path, PasteAsPath.Read(path));
        Assert.Equal(path, PasteAsPath.Read("  \"" + path + "\"  "));
        Assert.Equal(path, PasteAsPath.Read(new Uri(path).AbsoluteUri));
        Assert.Null(PasteAsPath.Read("Assets/logo.png"));
        Assert.Null(PasteAsPath.Read(path + "\n" + path));
        Assert.Null(PasteAsPath.Read("{ \"json\": true }"));
        Assert.Null(PasteAsPath.Read(""));
        Assert.True(PasteAsPath.IsUnder(path, Root));
        Assert.False(PasteAsPath.IsUnder(Root + " 2", Root));
    }

    [Fact]
    public void InCSharpAPathIsAStringRelativeToTheFilesProject()
    {
        var app = Project("App", (In("App", "Data", "seed.json"), null));
        var outcome = PasteAsPath.Convert(In("App", "Data", "seed.json"), PasteAsLanguage.CSharp, In("App", "Services", "Seeder.cs"), [app], In("My.sln"));
        Assert.Equal("\"Data/seed.json\"", outcome.Text);
        // A file of another project is reached from this one.
        var lib = Project("Lib");
        Assert.Equal("\"../Lib/Readme.txt\"", PasteAsPath.Convert(In("Lib", "Readme.txt"), PasteAsLanguage.CSharp, In("App", "A.cs"), [app, lib], In("My.sln")).Text);
    }

    [Fact]
    public void InXamlAPathIsShortWithinTheProjectAndAPackUriFromAnother()
    {
        var app = Project("App", (In("App", "Assets", "logo one.png"), null));
        var theme = Project("Theme", (In("Theme", "Icons", "close.png"), "Images/close.png"));
        var view = In("App", "Views", "MainWindow.xaml");
        Assert.Equal("/Assets/logo%20one.png", PasteAsPath.Convert(In("App", "Assets", "logo one.png"), PasteAsLanguage.Xaml, view, [app, theme], In("My.sln")).Text);
        // The logical path the project gives a linked file is what the URI names.
        Assert.Equal("pack://application:,,,/Theme;component/Images/close.png", PasteAsPath.Convert(In("Theme", "Icons", "close.png"), PasteAsLanguage.Xaml, view, [app, theme], In("My.sln")).Text);
    }

    [Fact]
    public void PathsThatAreNotTheSolutionsAreRefusedWithAReason()
    {
        var app = Project("App");
        var outside = Path.Combine(Path.GetTempPath(), "PasteAsPaths", "Elsewhere", "secret.txt");
        Assert.Contains("outside the solution", PasteAsPath.Convert(outside, PasteAsLanguage.CSharp, In("App", "A.cs"), [app], In("My.sln")).Refusal, StringComparison.Ordinal);
        Assert.Contains("does not hold a file path", PasteAsPath.Convert("not a path", PasteAsLanguage.CSharp, In("App", "A.cs"), [app], In("My.sln")).Refusal, StringComparison.Ordinal);
        Assert.Contains("not part of a loaded project", PasteAsPath.Convert(In("docs", "a.png"), PasteAsLanguage.Xaml, In("App", "A.xaml"), [app], In("My.sln")).Refusal, StringComparison.Ordinal);
    }
}
