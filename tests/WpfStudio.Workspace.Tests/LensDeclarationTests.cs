using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Core.Text;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// The editor leaves room for lens rows where <see cref="CSharpDeclarations"/> finds declarations, and the worker then sends
/// the rows there really are. Where the two disagree the code moves after it was drawn.
/// </summary>
public sealed class LensDeclarationTests
{
    private static readonly CSharpParseOptions Options = new(LanguageVersion.Preview, preprocessorSymbols: ["DEBUG", "TRACE", "NET", "NET10_0", "NET10_0_OR_GREATER", "WINDOWS"]);
    private static (int Start, int End)[] Sent(SyntaxTree tree) =>
        [.. WorkspaceEngine.LensDeclarations(tree.GetRoot()).Select(found => WorkspaceEngine.DeclarationSpan(found.Identifier)).Select(span => (span.Start, span.End))];

    /// <summary>A literal that ends too early or too late turns text into code, or code into text, from there on.</summary>
    [Theory]
    [InlineData("$\"{a /* } */} {{\"")]
    [InlineData("$\"{a /* \\\" ) */:N2} }}\"")]
    [InlineData("$\"{a // } \\\" {\n}\"")]
    [InlineData("$@\"{a // }\n /* { */ } \"\" {{\"")]
    [InlineData("$\"\"\"{a // } {\n}\"\"\"")]
    [InlineData("$$\"\"\"{ {{a /* }} */}} }\"\"\"")]
    [InlineData("$\"{a / 2} // {a}\"")]
    [InlineData("$\"{(a > 1 ? \"}\" : '}')} {a:0.0}\"")]
    public void LiteralsEndWhereTheCompilerEndsThem(string literal)
    {
        var text = $"class C\n{{\n    int a;\n    object M() => {literal};\n    void After() {{ }}\n}}\n";
        var tree = CSharpSyntaxTree.ParseText(text, Options);
        Assert.DoesNotContain(tree.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Equal(3, Sent(tree).Length);
        Assert.Equal(Sent(tree), CSharpDeclarations.FindSpans(text));
    }

    [Fact]
    public void TheEditorLeavesRoomForTheRowsTheWorkerSends()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WpfStudio.sln"))) directory = directory.Parent;
        int files = 0, declarations = 0;
        var wrong = new List<string>();
        foreach (var path in new[] { "src", "tests", "samples" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(directory!.FullName, folder), "*.cs", SearchOption.AllDirectories)))
        {
            if (path.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin")) continue;
            var text = File.ReadAllText(path);
            var tree = CSharpSyntaxTree.ParseText(text, Options);
            var sent = Sent(tree);
            var found = CSharpDeclarations.FindSpans(text);
            files++; declarations += sent.Length;
            wrong.AddRange(sent.Except(found).Select(span => $"missed {Place(span)}"));
            wrong.AddRange(found.Except(sent).Select(span => $"extra {Place(span)}"));
            string Place((int Start, int End) span) => $"{path}({Line(span.Start)} to {Line(span.End)})";
            int Line(int offset) => tree.GetText().Lines.GetLinePosition(offset).Line + 1;
        }
        Assert.True(files > 500 && declarations > 5000, $"Only {files} files with {declarations} declarations were compared.");
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong.Take(30)));
    }
}
