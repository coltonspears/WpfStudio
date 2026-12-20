using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

public sealed class TypeHierarchyTests
{
    private const string Chain = """
        namespace App;
        public abstract class Shape { public abstract double Area(); public virtual string Label => "shape"; public virtual void Draw() { } }
        public class Polygon : Shape { public override double Area() => 0; public override void Draw() { } }
        public class Rectangle : Polygon { public override double Area() => 1; public override string Label => "rectangle"; public void Resize() { } }
        public sealed class Square : Rectangle { public override double Area() => 2; }
        public class Triangle : Polygon { }
        public class Circle : Shape { public override double Area() => 3; }
        """;

    private const string Contracts = """
        namespace App;
        public interface IStore { void Save(); int Count { get; } }
        public interface IAudited : IStore { void Audit(); }
        public class Store : IAudited { public void Save() { } int IStore.Count => 0; public void Audit() { } }
        public class CachedStore : Store { }
        public sealed class MemoryStore : IStore { public void Save() { } public int Count => 0; }
        """;

    [Fact]
    public async Task AClassListsItsBaseChainWithTheMembersThatOverrideEachLevelAndItsDerivedTypes()
    {
        using var fixture = RoslynFixture.Create(Chain.Replace("public class Rectangle", "public class Rect$$angle", StringComparison.Ordinal));
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        var hierarchy = await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None);
        var nodes = hierarchy.Nodes;

        Assert.Equal(["object", "Shape", "Polygon", "Rectangle", "Square"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        Assert.Equal([TypeHierarchyRelation.Base, TypeHierarchyRelation.Base, TypeHierarchyRelation.Base, TypeHierarchyRelation.Self, TypeHierarchyRelation.Derived], nodes.Select(node => node.Relation).ToArray());
        Assert.Equal([0, 1, 2, 3, 4], nodes.Select(node => node.Depth).ToArray());
        Assert.Equal([-1, 0, 1, 2, 3], nodes.Select(node => node.Parent).ToArray());
        // Rectangle.Area overrides Polygon.Area, which overrides the abstract Shape.Area: it counts at both levels.
        Assert.Empty(nodes[0].Members);
        Assert.Equal(["Area", "Label"], Names(nodes[1]));
        Assert.Equal(["Area"], Names(nodes[2]));
        Assert.Equal(["Area"], Names(nodes[4]));
        Assert.False(hierarchy.Truncated);
        Assert.Equal("class", TypeHierarchy.KindOf(nodes[3].Type));
        Assert.Equal("Square", TypeHierarchy.Display(nodes[4].Type));
    }

    [Fact]
    public async Task DerivedTypesHangUnderTheirOwnBaseInNameOrder()
    {
        using var fixture = RoslynFixture.Create(Chain.Replace("public abstract class Shape", "public abstract class Sh$$ape", StringComparison.Ordinal));
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        var nodes = (await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None)).Nodes;
        Assert.Equal(["object", "Shape", "Circle", "Polygon", "Rectangle", "Square", "Triangle"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        Assert.Equal([0, 1, 2, 2, 3, 4, 3], nodes.Select(node => node.Depth).ToArray());
        Assert.Equal([-1, 0, 1, 1, 3, 4, 3], nodes.Select(node => node.Parent).ToArray());
        // A derived row names its members that override the type asked about's members, through any number of levels.
        Assert.Equal(["Area"], Names(nodes[2]));
        Assert.Equal(["Area", "Draw"], Names(nodes[3]));
        Assert.Equal(["Area", "Label"], Names(nodes[4]));
        Assert.Empty(nodes[6].Members);
    }

    [Fact]
    public async Task AClassListsItsInterfacesWithTheMembersThatImplementThemExplicitImplementationsToo()
    {
        using var fixture = RoslynFixture.Create(Contracts.Replace("public class Store :", "public class St$$ore :", StringComparison.Ordinal));
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        var nodes = (await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None)).Nodes;
        Assert.Equal(["IAudited", "IStore", "object", "Store", "CachedStore"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        Assert.Equal([TypeHierarchyRelation.Interface, TypeHierarchyRelation.Interface, TypeHierarchyRelation.Base, TypeHierarchyRelation.Self, TypeHierarchyRelation.Derived],
            nodes.Select(node => node.Relation).ToArray());
        Assert.Equal(["Audit"], Names(nodes[0]));
        Assert.Equal(["IStore.Count", "Save"], Names(nodes[1]));
        Assert.Equal([-1, -1, -1, 2, 3], nodes.Select(node => node.Parent).ToArray());
    }

    [Fact]
    public async Task AnInterfaceListsTheInterfacesExtendingItAndTheTypesImplementingItUnderThem()
    {
        using var fixture = RoslynFixture.Create(Contracts.Replace("public interface IStore", "public interface IS$$tore", StringComparison.Ordinal));
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        var nodes = (await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None)).Nodes;
        Assert.Equal(["IStore", "IAudited", "Store", "CachedStore", "MemoryStore"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        Assert.Equal([0, 1, 2, 3, 1], nodes.Select(node => node.Depth).ToArray());
        Assert.Equal([-1, 0, 1, 2, 0], nodes.Select(node => node.Parent).ToArray());
        Assert.Equal("interface", TypeHierarchy.KindOf(nodes[0].Type));
        Assert.Empty(nodes[1].Members);
        Assert.Equal(["IStore.Count", "Save"], Names(nodes[2]));
        Assert.Empty(nodes[3].Members);
        Assert.Equal(["Count", "Save"], Names(nodes[4]));
    }

    [Fact]
    public async Task GenericBasesAreShownAsConstructedAndTheirOverridesAreMapped()
    {
        const string source = """
            namespace App;
            public sealed class Customer { }
            public sealed class Order { }
            public class Repository<T> { public virtual void Add(T item) { } }
            public class Customers : Repository<Customer> { public override void Add(Customer item) { } }
            public interface IHandler<T> { void Handle(T message); }
            public sealed class OrderHandler : IHandler<Order> { public void Handle(Order message) { } }
            """;
        using (var fixture = RoslynFixture.Create(source.Replace("public class Customers", "public class Custo$$mers", StringComparison.Ordinal)))
        {
            var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
            var nodes = (await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None)).Nodes;
            Assert.Equal(["object", "Repository<Customer>", "Customers"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
            Assert.Equal(["Add"], Names(nodes[1]));
            Assert.Equal("T:App.Repository`1", TypeHierarchy.IdOf(nodes[1].Type));
        }
        using (var fixture = RoslynFixture.Create(source.Replace("public class Repository<T>", "public class Repos$$itory<T>", StringComparison.Ordinal)))
        {
            var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
            var nodes = (await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None)).Nodes;
            Assert.Equal(["object", "Repository<T>", "Customers"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
            Assert.Equal(["Add"], Names(nodes[2]));
        }
        using (var fixture = RoslynFixture.Create(source.Replace("public interface IHandler<T>", "public interface IHan$$dler<T>", StringComparison.Ordinal)))
        {
            var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
            var nodes = (await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None)).Nodes;
            Assert.Equal(["IHandler<T>", "OrderHandler"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
            Assert.Equal(["Handle"], Names(nodes[1]));
        }
    }

    [Fact]
    public async Task RecordsShowTheirKindAndLeaveOutTheMembersTheCompilerWrites()
    {
        using var fixture = RoslynFixture.Create("""
            namespace App;
            public record Shape(string Name);
            public sealed record Cir$$cle(string Name, double Radius) : Shape(Name) { public override string ToString() => Name; }
            public readonly record struct Point(int X, int Y);
            """);
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        var nodes = (await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None)).Nodes;
        var bases = nodes.Where(node => node.Relation == TypeHierarchyRelation.Base).ToArray();
        Assert.Equal(["object", "Shape"], bases.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        Assert.Equal(["ToString"], Names(bases[0]));
        Assert.Equal(["ToString"], Names(bases[1]));
        Assert.Contains(nodes, node => node.Relation == TypeHierarchyRelation.Interface && TypeHierarchy.Display(node.Type) == "IEquatable<Circle>");
        Assert.Equal("record", TypeHierarchy.KindOf(nodes.Single(node => node.Relation == TypeHierarchyRelation.Self).Type));
        var point = (await fixture.Document.Project.GetCompilationAsync())!.GetTypeByMetadataName("App.Point")!;
        Assert.Equal("record struct", TypeHierarchy.KindOf(point));
    }

    [Fact]
    public async Task APartialTypeIsOneTypeWhicheverPartIsAskedFrom()
    {
        using var fixture = RoslynFixture.Create(
            "namespace App; public partial class Vi$$ew { public void Load() { } }",
            "namespace App; public partial class View : Page { }",
            "namespace App; public class Page { public virtual void OnShown() { } } public partial class View { public override void OnShown() { } } public class DetailView : View { }");
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        var nodes = (await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None)).Nodes;
        Assert.Equal(["object", "Page", "View", "DetailView"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        Assert.Equal(["OnShown"], Names(nodes[1]));
        // The row leads to one declaration, the first part by file.
        var declaration = TypeHierarchy.DeclarationOf(nodes[2].Type, fixture.Solution);
        Assert.EndsWith("Source0.cs", declaration!.SourceTree!.FilePath, StringComparison.Ordinal);
        Assert.Null(TypeHierarchy.DeclarationOf(nodes[0].Type, fixture.Solution));
    }

    [Fact]
    public async Task ATypeWithNoRelativesHasOnlyItselfAndObject()
    {
        using var fixture = RoslynFixture.Create("namespace App; public static class Hel$$pers { } public interface IMarker { }");
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        var nodes = (await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None)).Nodes;
        Assert.Equal(["object", "Helpers"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        // Every class derives from object: its derived types are not searched for, and the answer says the list is incomplete.
        var root = await TypeHierarchy.BuildAsync(nodes[0].Type, fixture.Solution, CancellationToken.None);
        Assert.True(root.Truncated);
        Assert.Equal(TypeHierarchyRelation.Self, Assert.Single(root.Nodes).Relation);

        var marker = (await fixture.Document.Project.GetCompilationAsync())!.GetTypeByMetadataName("App.IMarker")!;
        var alone = await TypeHierarchy.BuildAsync(marker, fixture.Solution, CancellationToken.None);
        var node = Assert.Single(alone.Nodes);
        Assert.Equal(TypeHierarchyRelation.Self, node.Relation);
        Assert.Equal((0, -1), (node.Depth, node.Parent));
    }

    [Fact]
    public async Task AMemberOrAPlaceInsideAMemberAsksAboutItsType()
    {
        using var fixture = RoslynFixture.Create(Chain.Replace("public override string Label => \"rectangle\";", "public override string Label => \"rect$$angle\";", StringComparison.Ordinal));
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        Assert.Equal("Rectangle", TypeHierarchy.Display(type!));
        var text = (await fixture.Document.GetTextAsync()).ToString();
        var named = await TypeHierarchy.TypeAtAsync(fixture.Document, text.IndexOf(": Shape", StringComparison.Ordinal) + 3, CancellationToken.None);
        Assert.Equal("Shape", TypeHierarchy.Display(named!));
        Assert.Null(await TypeHierarchy.TypeAtAsync(fixture.Document, 0, CancellationToken.None));
    }

    [Fact]
    public async Task DerivedTypesInAnotherProjectOfTheSolutionAreFound()
    {
        using var workspace = new AdhocWorkspace();
        var library = AddProject(workspace, "Library", "namespace Lib; public class ViewModelBase { public virtual void OnLoaded() { } }");
        var app = AddProject(workspace, "App", "namespace App; public sealed class MainViewModel : Lib.ViewModelBase { public override void OnLoaded() { } }", library.Id);
        var solution = workspace.CurrentSolution;
        var compilation = await solution.GetProject(library.Id)!.GetCompilationAsync();
        var root = compilation!.GetTypeByMetadataName("Lib.ViewModelBase")!;

        var nodes = (await TypeHierarchy.BuildAsync(root, solution, CancellationToken.None)).Nodes;
        Assert.Equal(["object", "ViewModelBase", "MainViewModel"], nodes.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        Assert.Equal(["OnLoaded"], Names(nodes[2]));
        var declaration = TypeHierarchy.DeclarationOf(nodes[2].Type, solution)!;
        Assert.Equal(app.Id, solution.GetDocument(declaration.SourceTree)!.Project.Id);

        // A row can become the start of a new hierarchy by its id, found in whichever project declares it.
        var again = await TypeHierarchy.FromIdAsync(solution, TypeHierarchy.IdOf(nodes[2].Type)!, CancellationToken.None);
        Assert.Equal("MainViewModel", TypeHierarchy.Display(again!));
        Assert.Null(await TypeHierarchy.FromIdAsync(solution, "T:App.Gone", CancellationToken.None));
    }

    [Fact]
    public async Task AFrameworkInterfaceListsTheSolutionsImplementations()
    {
        using var workspace = new AdhocWorkspace();
        var app = AddProject(workspace, "App", "namespace App; public sealed class Handle : System.IDisposable { public void Dispose() { } } public sealed class Plain { } public sealed class Spool : System.IO.MemoryStream { }");
        var solution = workspace.CurrentSolution;
        var compilation = (await solution.GetProject(app.Id)!.GetCompilationAsync())!;

        // IDisposable is one of the compiler's special types, as object is, but only object's subtypes are the whole solution.
        // Of the hundreds of types that implement it, the solution's own are listed, with the framework types between them and it.
        var disposable = await TypeHierarchy.BuildAsync(compilation.GetSpecialType(SpecialType.System_IDisposable), solution, CancellationToken.None);
        Assert.False(disposable.Truncated);
        var implementing = disposable.Nodes.Where(node => node.Relation == TypeHierarchyRelation.Derived).ToArray();
        Assert.Equal(["Handle", "MemoryStream", "Spool", "Stream"], implementing.Select(node => TypeHierarchy.Display(node.Type)).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(["Dispose"], Names(implementing.Single(node => TypeHierarchy.Display(node.Type) == "Handle")));

        // A framework class asked about lists the solution's types under the framework types they really derive from.
        var stream = await TypeHierarchy.BuildAsync(compilation.GetTypeByMetadataName("System.IO.Stream")!, solution, CancellationToken.None);
        var below = stream.Nodes.Where(node => node.Relation == TypeHierarchyRelation.Derived).ToArray();
        Assert.Equal(["MemoryStream", "Spool"], below.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        Assert.Same(below[0], stream.Nodes[below[1].Parent]);

        foreach (var universal in new[] { SpecialType.System_Object, SpecialType.System_ValueType, SpecialType.System_Enum, SpecialType.System_MulticastDelegate })
        {
            var all = await TypeHierarchy.BuildAsync(compilation.GetSpecialType(universal), solution, CancellationToken.None);
            Assert.True(all.Truncated);
            Assert.DoesNotContain(all.Nodes, node => node.Relation == TypeHierarchyRelation.Derived);
        }
    }

    [Fact]
    public async Task TypesOfTheSameNameInTwoProjectsAreBothListedAndOneFileInTwoProjectsOnce()
    {
        using var workspace = new AdhocWorkspace();
        var library = AddProject(workspace, "Library", "namespace Lib; public class ViewModelBase { }");
        // Two applications each declare App.MainViewModel in a file of their own: two types with one documentation id.
        var first = AddProject(workspace, "First", "namespace App; public sealed class MainViewModel : Lib.ViewModelBase { }", library.Id);
        var second = AddProject(workspace, "Second", "namespace App; public sealed class MainViewModel : Lib.ViewModelBase { }", library.Id);
        // One file compiled into two projects, as a multi-targeted or linked file is: one declaration.
        var shared = Path.Combine(Path.GetTempPath(), "WpfStudio.Fixture", "Shared", "SharedViewModel.cs");
        AddProject(workspace, "ThirdA", "namespace App; public sealed class SharedViewModel : Lib.ViewModelBase { }", library.Id, shared);
        AddProject(workspace, "ThirdB", "namespace App; public sealed class SharedViewModel : Lib.ViewModelBase { }", library.Id, shared);
        var solution = workspace.CurrentSolution;
        var root = (await solution.GetProject(library.Id)!.GetCompilationAsync())!.GetTypeByMetadataName("Lib.ViewModelBase")!;

        var derived = (await TypeHierarchy.BuildAsync(root, solution, CancellationToken.None)).Nodes.Where(node => node.Relation == TypeHierarchyRelation.Derived).ToArray();
        Assert.Equal(["MainViewModel", "MainViewModel", "SharedViewModel"], derived.Select(node => TypeHierarchy.Display(node.Type)).ToArray());
        var projects = derived.Take(2).Select(node => solution.GetDocument(TypeHierarchy.DeclarationOf(node.Type, solution)!.SourceTree)!.Project.Id).ToHashSet();
        Assert.Equal([first.Id, second.Id], projects.OrderBy(id => id == first.Id ? 0 : 1).ToArray());
    }

    [Fact]
    public async Task DerivedTypesAreCutAtTheLimitAndTheCutIsReported()
    {
        using var fixture = RoslynFixture.Create(Chain.Replace("public abstract class Shape", "public abstract class Sh$$ape", StringComparison.Ordinal));
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        var limit = TypeHierarchy.DerivedLimit;
        try
        {
            TypeHierarchy.DerivedLimit = 2;
            var hierarchy = await TypeHierarchy.BuildAsync(type!, fixture.Solution, CancellationToken.None);
            Assert.True(hierarchy.Truncated);
            Assert.Equal(2, hierarchy.Nodes.Count(node => node.Relation == TypeHierarchyRelation.Derived));
        }
        finally
        {
            TypeHierarchy.DerivedLimit = limit;
        }
    }

    [Fact]
    public async Task ACancelledRequestStops()
    {
        using var fixture = RoslynFixture.Create(Chain.Replace("public abstract class Shape", "public abstract class Sh$$ape", StringComparison.Ordinal));
        var type = await TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, CancellationToken.None);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TypeHierarchy.BuildAsync(type!, fixture.Solution, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TypeHierarchy.TypeAtAsync(fixture.Document, fixture.Position, cancelled.Token));
    }

    [Fact]
    public async Task GoToBaseLeadsFromAMemberToWhatItOverridesOrImplementsAndFromATypeToItsBase()
    {
        using var fixture = RoslynFixture.Create(Chain, Contracts, """
            namespace App;
            public interface ILog { void Write(string text); }
            public interface ISink { void Write(string text); }
            public sealed class Both : Polygon, ILog, ISink
            {
                public void Write(string text) { }
                public override double Area() { var inside = 1; return inside; }
                public int Size { get { return 0; } }
            }
            public abstract class Writer : ILog { public abstract void Write(string text); }
            public sealed class FileWriter : Writer { public override void Write(string text) { } }
            """);
        var solution = fixture.Solution;
        var third = solution.Projects.Single().Documents.Single(document => document.FilePath!.EndsWith("Source2.cs", StringComparison.Ordinal));
        async Task<string[]> Bases(Document document, string marker, int offset = 0)
        {
            var source = (await document.GetTextAsync()).ToString();
            var subject = await TypeHierarchy.BaseSubjectAsync(document, source.IndexOf(marker, StringComparison.Ordinal) + offset, CancellationToken.None);
            return subject is null ? ["(none)"] : TypeHierarchy.BasesOf(subject).Select(TypeHierarchy.DisplayTarget).ToArray();
        }

        // One method implementing two interfaces' members: both, so the shell offers a choice.
        Assert.Equal(["ILog.Write", "ISink.Write"], await Bases(third, "void Write(string text) { }", 6));
        // Inside a member's body the member is the subject.
        Assert.Equal(["Polygon.Area"], await Bases(third, "inside = 1"));
        // A member that overrides and implements nothing has no base; an accessor stands for its property.
        Assert.Empty(await Bases(third, "return 0"));
        Assert.Equal(["Polygon"], await Bases(third, "class Both", 7));
        // An override of an abstract implementation leads to the member it overrides; that one leads to the interface.
        Assert.Equal(["Writer.Write"], await Bases(third, "override void Write", 16));
        Assert.Equal(["ILog.Write"], await Bases(third, "abstract void Write", 16));

        // The override counts as implementing the interface member in the hierarchy, as it is what runs.
        var fileWriter = (await third.Project.GetCompilationAsync())!.GetTypeByMetadataName("App.FileWriter")!;
        var nodes = (await TypeHierarchy.BuildAsync(fileWriter, solution, CancellationToken.None)).Nodes;
        Assert.Equal(["Write"], Names(nodes.Single(node => node.Relation == TypeHierarchyRelation.Interface)));

        var first = fixture.Document;
        Assert.Equal(["Polygon.Area"], await Bases(first, "public override double Area() => 1", 24));
        Assert.Equal(["Shape.Label"], await Bases(first, "Label => \"rectangle\"", 2));
        Assert.Equal(["object"], await Bases(first, "abstract class Shape", 16));

        var second = solution.Projects.Single().Documents.Single(document => document.FilePath!.EndsWith("Source1.cs", StringComparison.Ordinal));
        Assert.Equal(["IStore.Count"], await Bases(second, "int IStore.Count", 12));
        Assert.Equal(["IStore.Save"], await Bases(second, "public void Save() { } int", 13));
        Assert.Equal(["IStore"], await Bases(second, "interface IAudited", 11));
        Assert.Empty(await Bases(second, "interface IStore", 11));
    }

    [Fact]
    public void AXamlElementAsksAboutItsTypeAndARootWithXClassAboutTheClass()
    {
        var tree = CSharpSyntaxTree.ParseText("namespace App { public class Base { } public class Card : Base { } public class MainView : Card { } }");
        var compilation = CSharpCompilation.Create("App", [tree], [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        const string xaml = """
            <local:Card xmlns:local="clr-namespace:App" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.MainView">
              <local:Card.Tag>
                <local:Base />
              </local:Card.Tag>
              <local:Card />
            </local:Card>
            """;
        string? At(string marker, int offset = 0) => TypeHierarchy.TypeAtXaml(xaml, xaml.IndexOf(marker, StringComparison.Ordinal) + offset, compilation, CancellationToken.None) is { } type
            ? TypeHierarchy.Display(type) : null;
        Assert.Equal("MainView", At("local:Card xmlns", 3));
        Assert.Equal("Base", At("local:Base", 8));
        // A property element belongs to its owner; the space between children belongs to the element around them.
        Assert.Equal("MainView", At("local:Card.Tag>", 8));
        Assert.Equal("Card", At("<local:Card />", 4));
        Assert.Equal("MainView", At("</local:Card.Tag>", 17));
        Assert.Null(TypeHierarchy.TypeAtXaml("<Unknown />", 3, compilation, CancellationToken.None));
    }

    [Fact]
    public void TheFilterKeepsMatchesWithTheRowsAboveThemAndTheSummaryCountsEachPart()
    {
        TypeHierarchyNode Node(string name, TypeHierarchyRelation relation, int depth, int parent, params string[] members) =>
            new(name, "T:" + name, relation == TypeHierarchyRelation.Interface ? "interface" : "class", relation, depth, parent, null, null, members);
        TypeHierarchyNode[] nodes =
        [
            Node("IDisposable", TypeHierarchyRelation.Interface, 0, -1, "Dispose"),
            Node("object", TypeHierarchyRelation.Base, 0, -1),
            Node("Shape", TypeHierarchyRelation.Base, 1, 1, "Area"),
            Node("Polygon", TypeHierarchyRelation.Self, 2, 2),
            Node("Rectangle", TypeHierarchyRelation.Derived, 3, 3),
            Node("Square", TypeHierarchyRelation.Derived, 4, 4),
            Node("Triangle", TypeHierarchyRelation.Derived, 3, 3)
        ];
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], TypeHierarchyRows.Matching(nodes, "  "));
        Assert.Equal([1, 2, 3, 4, 5], TypeHierarchyRows.Matching(nodes, "squ"));
        Assert.Equal([0, 1, 2, 3], TypeHierarchyRows.Matching(nodes, "dispose"));
        Assert.Equal([1, 2, 3], TypeHierarchyRows.Matching(nodes, "nothing like it"));

        var result = new TypeHierarchyResult("Polygon", "T:Polygon", nodes);
        Assert.Equal("2 base types, 1 interface, 3 derived types", TypeHierarchyRows.Summary(result));
        Assert.Equal("2 base types, 1 interface, 3 derived types (more derived types are not listed)", TypeHierarchyRows.Summary(result with { Truncated = true }));
        var contract = new TypeHierarchyResult("IStore", "T:IStore", [Node("IStore", TypeHierarchyRelation.Self, 0, -1) with { Kind = "interface" }]);
        Assert.Equal("no base types, interfaces or derived types", TypeHierarchyRows.Summary(contract));
    }

    private static string[] Names(TypeHierarchy.Node node) => node.Members.Select(TypeHierarchy.DisplayMember).Order(StringComparer.Ordinal).ToArray();

    private static readonly IReadOnlyList<MetadataReference> PlatformReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static Project AddProject(AdhocWorkspace workspace, string name, string source, ProjectId? reference = null, string? sourcePath = null)
    {
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), name, name, LanguageNames.CSharp,
            filePath: Path.Combine(Path.GetTempPath(), "WpfStudio.Fixture", name, name + ".csproj"),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary), metadataReferences: PlatformReferences,
            projectReferences: reference is null ? [] : [new ProjectReference(reference)]));
        var path = sourcePath ?? Path.Combine(Path.GetTempPath(), "WpfStudio.Fixture", name, name + ".cs");
        workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(project.Id), name + ".cs",
            loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source), VersionStamp.Create(), path)), filePath: path));
        return workspace.CurrentSolution.GetProject(project.Id)!;
    }
}
