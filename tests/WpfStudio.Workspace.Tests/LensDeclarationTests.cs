using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Core.Text;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// The editor leaves room for lens rows where <see cref="CSharpDeclarations"/> finds declarations, and the worker then sends
/// the rows there really are. Where the two disagree the code moves after it was drawn.
/// </summary>
public sealed class LensDeclarationTests
{
    [Fact]
    public void TheEditorLeavesRoomForTheRowsTheWorkerSends()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WpfStudio.sln"))) directory = directory.Parent;
        var options = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["DEBUG", "TRACE", "NET", "NET10_0", "NET10_0_OR_GREATER", "WINDOWS"]);
        int files = 0, declarations = 0;
        var wrong = new List<string>();
        foreach (var path in new[] { "src", "tests", "samples" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(directory!.FullName, folder), "*.cs", SearchOption.AllDirectories)))
        {
            if (path.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin")) continue;
            var text = File.ReadAllText(path);
            var tree = CSharpSyntaxTree.ParseText(text, options);
            var sent = WorkspaceEngine.LensDeclarations(tree.GetRoot()).Select(found => WorkspaceEngine.DeclarationSpan(found.Identifier).Start).ToArray();
            var found = CSharpDeclarations.Find(text);
            files++; declarations += sent.Length;
            wrong.AddRange(sent.Except(found).Select(start => $"missed {Place(start)}"));
            wrong.AddRange(found.Except(sent).Select(start => $"extra {Place(start)}"));
            string Place(int start) => $"{path}({tree.GetText().Lines.GetLinePosition(start).Line + 1})";
        }
        Assert.True(files > 500 && declarations > 5000, $"Only {files} files with {declarations} declarations were compared.");
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong.Take(30)));
    }
}
