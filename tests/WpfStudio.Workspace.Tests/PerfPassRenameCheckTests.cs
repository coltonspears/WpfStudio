using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Rename;
using Microsoft.CodeAnalysis.Text;

namespace WpfStudio.Workspace.Tests;

/// <summary>Which projects a rename compiles to make sure it adds no error: what it edits, and what depends on edits others can see.</summary>
public sealed class PerfPassRenameCheckTests
{
    private static readonly IReadOnlyList<MetadataReference> PlatformReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private const string Users = "namespace App; public static class Use { public static int Read(Lib.Store store) => store.Count; }";

    [Theory]
    // Nothing outside the class can use these, so the projects that depend on the library cannot notice the new name.
    [InlineData("public class Store { private int _count; public int Count => _count; }", "_count", "_total", "Lib")]
    [InlineData("public class Store { public int Count => Next(); private int Next() => 0; }", "Next", "Following", "Lib")]
    // Every other project can see these.
    [InlineData("public class Store { public int Count => 0; public int Unused => 1; }", "Unused", "Spare", "Lib Mid App")]
    [InlineData("public class Store { internal int Hidden; public int Count => Hidden; }", "Hidden", "Covered", "Lib Mid App")]
    // A source generator may make something public of a private member of these.
    [InlineData("public partial class Store { private int _count; public int Count => _count; }", "_count", "_total", "Lib Mid App")]
    [InlineData("public class Store { [System.Obsolete] private int _count; public int Count => 0; }", "_count", "_total", "Lib Mid App")]
    // A struct's fields decide how others may use it.
    [InlineData("public struct Store { private int _count; public int Count => _count; }", "_count", "_total", "Lib Mid App")]
    public async Task ARenameCompilesTheProjectsThatDependOnTheEditOnlyWhenTheyCanSeeIt(string library, string name, string newName, string expected)
    {
        using var workspace = new AdhocWorkspace();
        var solution = Solution(workspace, library, Users);
        var symbol = await DeclaredAsync(solution, name);
        var after = await Renamer.RenameSymbolAsync(solution, symbol, new SymbolRenameOptions(), newName);

        var checkedProjects = await WorkspaceEngine.RenameCheckedProjectsAsync(solution, after, [name, newName], CancellationToken.None);

        Assert.Equal(expected.Split(' ').Order(), checkedProjects.Select(id => after.GetProject(id)!.Name).Order());
        // Without the names, every project that depends on the edit is compiled.
        Assert.Equal(["App", "Lib", "Mid"], (await WorkspaceEngine.RenameCheckedProjectsAsync(solution, after, null, CancellationToken.None))
            .Select(id => after.GetProject(id)!.Name).Order());
    }

    [Theory]
    // The other project cannot use the field, yet names it. That is an error already, and the rename changes how it reads.
    [InlineData("public static int Read(Lib.Store store) => store._count;")]
    // The same identifier, spelled with a Unicode escape or the verbatim prefix.
    [InlineData("public static int Read(Lib.Store store) => store.\\u005fcount;")]
    [InlineData("public static int Read(Lib.Store store) => store.\\U0000005fcount;")]
    [InlineData("public static int Read(Lib.Store store) => store.@_count;")]
    // Its own member has the new name.
    [InlineData("public static int _total = 1; public static int Read(Lib.Store store) => store.Count;")]
    public async Task APrivateRenameCompilesADependentProjectThatHasEitherName(string use)
    {
        using var workspace = new AdhocWorkspace();
        var solution = Solution(workspace, "public class Store { private int _count; public int Count => _count; }",
            "namespace App; public static class Use { " + use + " }");
        var after = await Renamer.RenameSymbolAsync(solution, await DeclaredAsync(solution, "_count"), new SymbolRenameOptions(), "_total");
        Assert.Equal(use, (await after.Projects.Single(project => project.Name == "App").Documents.Single().GetTextAsync()).ToString()[41..^2]);

        var checkedProjects = await WorkspaceEngine.RenameCheckedProjectsAsync(solution, after, ["_count", "_total"], CancellationToken.None);

        Assert.Equal(["App", "Lib"], checkedProjects.Select(id => after.GetProject(id)!.Name).Order());
    }

    [Fact]
    public async Task OnlyNamesThatNothingButCodeCanHoldAreRenamedWithoutAWarning()
    {
        using var workspace = new AdhocWorkspace();
        var solution = Solution(workspace, "public class Store { private int _count; [System.Obsolete] private int _name; public int Count => _count; private int Total => 1; }", "");

        Assert.True(WorkspaceEngine.IsOnlyNamedInCode(await DeclaredAsync(solution, "_count")));
        // A generator may make a property of a field with an attribute, and a binding can name that one.
        Assert.False(WorkspaceEngine.IsOnlyNamedInCode(await DeclaredAsync(solution, "_name")));
        Assert.False(WorkspaceEngine.IsOnlyNamedInCode(await DeclaredAsync(solution, "Count")));
        Assert.False(WorkspaceEngine.IsOnlyNamedInCode(await DeclaredAsync(solution, "Total")));
    }

    [Fact]
    public async Task ALocalVariableRenameCompilesOnlyItsOwnProjectEvenWhereOthersUseTheName()
    {
        using var workspace = new AdhocWorkspace();
        var solution = Solution(workspace, "public class Store { public int Count { get { var total = 1; return total; } } }",
            "namespace App; public static class Use { public static int Read(Lib.Store store) { var total = store.Count; return total; } }");
        var library = solution.Projects.Single(project => project.Name == "Lib");
        var tree = (await library.Documents.Single().GetSyntaxTreeAsync())!;
        var model = (await library.GetCompilationAsync())!.GetSemanticModel(tree);
        var local = model.GetDeclaredSymbol((await tree.GetRootAsync()).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax>().Single())!;
        Assert.True(WorkspaceEngine.IsLocalToABody(local));
        Assert.False(WorkspaceEngine.IsLocalToABody(await DeclaredAsync(solution, "Count")));
        var after = await Renamer.RenameSymbolAsync(solution, local, new SymbolRenameOptions(), "sum");

        var checkedProjects = await WorkspaceEngine.RenameCheckedProjectsAsync(solution, after, [], CancellationToken.None);

        Assert.Equal(["Lib"], checkedProjects.Select(id => after.GetProject(id)!.Name));
    }

    [Theory]
    [InlineData("store._count")]
    [InlineData("store.\\u005fcount")]
    [InlineData("store.@_count")]
    public async Task ARenameThatChangesAnErrorInADependentProjectIsStillRefused(string use)
    {
        using var workspace = new AdhocWorkspace();
        var solution = Solution(workspace, "public class Store { private int _count; public int Count => _count; }",
            "namespace App; public static class Use { public static int Read(Lib.Store store) => " + use + "; }");
        var after = await Renamer.RenameSymbolAsync(solution, await DeclaredAsync(solution, "_count"), new SymbolRenameOptions(), "_total");

        // The inaccessible field becomes a missing one: a different error the rename would add.
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            WorkspaceEngine.CheckRenameCompilerErrorsAsync(solution, after, CancellationToken.None, ["_count", "_total"]));
        Assert.StartsWith("Rename introduces a compiler conflict", refused.Message);

        using var clean = new AdhocWorkspace();
        var unused = Solution(clean, "public class Store { private int _count; public int Count => _count; }", Users);
        await WorkspaceEngine.CheckRenameCompilerErrorsAsync(unused,
            await Renamer.RenameSymbolAsync(unused, await DeclaredAsync(unused, "_count"), new SymbolRenameOptions(), "_total"), CancellationToken.None, ["_count", "_total"]);
    }

    /// <summary>Lib, Mid that references it and declares nothing that uses it, and App that references both.</summary>
    private static Solution Solution(AdhocWorkspace workspace, string library, string app)
    {
        var lib = Project(workspace, "Lib", "namespace Lib; " + library);
        var mid = Project(workspace, "Mid", "namespace Mid; public static class Nothing { }", lib.Id);
        Project(workspace, "App", app, lib.Id, mid.Id);
        return workspace.CurrentSolution;
    }

    private static Project Project(AdhocWorkspace workspace, string name, string source, params ProjectId[] references)
    {
        var id = ProjectId.CreateNewId();
        var project = workspace.AddProject(ProjectInfo.Create(id, VersionStamp.Create(), name, name, LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            metadataReferences: PlatformReferences, projectReferences: references.Select(reference => new ProjectReference(reference))));
        workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(id), name + ".cs",
            loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source), VersionStamp.Create())), filePath: Path.Combine(Path.GetTempPath(), "PerfPass", name + ".cs")));
        return workspace.CurrentSolution.GetProject(id)!;
    }

    private static async Task<ISymbol> DeclaredAsync(Solution solution, string name)
    {
        var compilation = (await solution.Projects.Single(project => project.Name == "Lib").GetCompilationAsync())!;
        return compilation.GetTypeByMetadataName("Lib.Store")!.GetMembers(name).Single();
    }
}
