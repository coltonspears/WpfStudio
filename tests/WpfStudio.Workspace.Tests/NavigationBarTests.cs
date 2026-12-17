using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>The types and members the navigation bar above a C# editor lists, and which of them the caret is in.</summary>
public sealed class NavigationBarTests
{
    private static IReadOnlyList<OutlineEntry> Outline(string text) => SyntaxOutline.Declarations(CSharpSyntaxTree.ParseText(text.ReplaceLineEndings("\n")).GetRoot(), CancellationToken.None);

    private static (IReadOnlyList<OutlineEntry> Outline, int Caret) Marked(string marked)
    {
        marked = marked.ReplaceLineEndings("\n");
        int caret = marked.IndexOf('|');
        return (Outline(marked.Remove(caret, 1)), caret);
    }

    [Fact]
    public void NestedTypesFollowTheirContainerOneLevelDeeper()
    {
        var types = NavigationBar.Types(Outline("""
            namespace Shop;
            public class Cart<T>
            {
                public int Count;
                private sealed record Line(string Sku);
                public struct Totals { public enum Kind { Net, Gross } }
            }
            interface IStore { void Save(); }
            delegate void Changed(object sender);
            """));
        Assert.Equal([("Cart<T>", "Cart", 0), ("Line", "Cart.Line", 1), ("Totals", "Cart.Totals", 1), ("Kind", "Cart.Totals.Kind", 2), ("IStore", "IStore", 0), ("Changed(object sender)", "Changed", 0)],
            types.Select(type => (type.Name, type.FullName, type.Depth)));
        Assert.Equal(["Class", "Record", "Struct", "Enum", "Interface", "Delegate"], types.Select(type => type.Kind));
    }

    [Fact]
    public void MembersAreThoseOfTheTypeTheCaretIsIn()
    {
        var (outline, caret) = Marked("""
            class Outer
            {
                int _count;
                void Run() { }
                class Inner
                {
                    public string Name { get; set; }
                    public void Go() { var x = |1; }
                }
                void After() { }
            }
            """);
        var types = NavigationBar.Types(outline);
        var type = NavigationBar.TypeAt(types, caret);
        Assert.Equal("Outer.Inner", type!.FullName);
        var members = NavigationBar.Members(outline, type);
        Assert.Equal(["Name", "Go()"], members.Select(member => member.Name));
        Assert.Equal("Go()", NavigationBar.MemberAt(members, caret)!.Name);
        Assert.Equal(["_count", "Run()", "After()"], NavigationBar.Members(outline, types[0]).Select(member => member.Name));
    }

    [Fact]
    public void MembersSortByNameOnRequest()
    {
        var outline = Outline("class C { void Zed() { } int beta; C() { } void Alpha(int a) { } void Alpha() { } }");
        var type = NavigationBar.Types(outline)[0];
        Assert.Equal(["Zed()", "beta", "C()", "Alpha(int a)", "Alpha()"], NavigationBar.Members(outline, type).Select(member => member.Name));
        Assert.Equal(["Alpha(int a)", "Alpha()", "beta", "C()", "Zed()"], NavigationBar.Members(outline, type, byName: true).Select(member => member.Name));
    }

    [Fact]
    public void RecordsListTheirDeclaredMembers()
    {
        var outline = Outline("public record Order(int Id, string Customer) { public decimal Total { get; init; } public override string ToString() => Customer; }");
        var type = Assert.Single(NavigationBar.Types(outline));
        Assert.Equal(("Order", "Record"), (type.Name, type.Kind));
        Assert.Equal(["Total", "ToString()"], NavigationBar.Members(outline, type).Select(member => member.Name));
    }

    [Fact]
    public void PartsOfAPartialTypeInOneFileShareTheirMembers()
    {
        var (outline, caret) = Marked("""
            partial class View { void A() { } }
            partial class View { void B() { | } }
            """);
        var types = NavigationBar.Types(outline);
        Assert.Equal(2, types.Count);
        var type = NavigationBar.TypeAt(types, caret)!;
        Assert.Equal(types[1], type);
        Assert.Equal(["A()", "B()"], NavigationBar.Members(outline, type).Select(member => member.Name));
        Assert.Equal("B()", NavigationBar.MemberAt(NavigationBar.Members(outline, type), caret)!.Name);
    }

    [Fact]
    public void TypesOfOneNameInDifferentNamespacesKeepTheirOwnMembers()
    {
        var (outline, caret) = Marked("""
            namespace A { class C { void Foo() { } } }
            namespace B { class C { void Bar() { | } } }
            namespace B { partial class D { void One() { } } }
            namespace B { partial class D { void Two() { } } }
            """);
        var types = NavigationBar.Types(outline);
        Assert.Equal(["Foo()"], NavigationBar.Members(outline, types[0]).Select(member => member.Name));
        Assert.Equal(["Bar()"], NavigationBar.Members(outline, NavigationBar.TypeAt(types, caret)).Select(member => member.Name));
        // Parts of one partial type in blocks of the same namespace are still one type.
        Assert.Equal(["One()", "Two()"], NavigationBar.Members(outline, types[2]).Select(member => member.Name));
    }

    [Fact]
    public void TopLevelStatementsAreATypeWhoseMembersAreTheirLocalFunctions()
    {
        var (outline, caret) = Marked("""
            using System;
            Console.WriteLine(Twice(2));
            int Twice(int value) => value * |2;
            static void Log(string text) { }
            class Helper { void Help() { } }
            """);
        var types = NavigationBar.Types(outline);
        Assert.Equal([NavigationBar.TopLevelKind, "Class"], types.Select(type => type.Kind));
        var type = NavigationBar.TypeAt(types, caret)!;
        Assert.True(type.IsTopLevel);
        var members = NavigationBar.Members(outline, type);
        Assert.Equal(["Twice(int value)", "Log(string text)"], members.Select(member => member.Name));
        Assert.Equal("Twice(int value)", NavigationBar.MemberAt(members, caret)!.Name);
        Assert.Equal(["Help()"], NavigationBar.Members(outline, types[1]).Select(member => member.Name));
    }

    [Fact]
    public void RegionsDoNotHideMembersAndInactiveBranchesAreNotCode()
    {
        var outline = Outline("""
            class Settings
            {
                #region Storage
                public string Path { get; set; }
                #endregion
            #if NEVER_DEFINED
                public void Hidden() { }
            #else
                public void Shown() { }
            #endif
            }
            """);
        Assert.Equal(["Path", "Shown()"], NavigationBar.Members(outline, NavigationBar.Types(outline)[0]).Select(member => member.Name));
    }

    [Fact]
    public void AFileWithSyntaxErrorsStillListsWhatParses()
    {
        var (outline, caret) = Marked("""
            class Broken
            {
                public void First( { }
                public int Second => |;
                public void Third() { if (x }
            """);
        var type = NavigationBar.TypeAt(NavigationBar.Types(outline), caret);
        Assert.Equal("Broken", type!.Name);
        var names = NavigationBar.Members(outline, type).Select(member => NavigationBar.SimpleName(member.Name)).ToArray();
        Assert.Contains("Second", names);
        Assert.Contains("Third", names);
    }

    [Fact]
    public void OutsideEveryTypeTheNextTypeIsOffered()
    {
        var (outline, caret) = Marked("""
            using System;|
            namespace Shop;
            class First { }
            class Second { }
            """);
        var types = NavigationBar.Types(outline);
        Assert.Equal("First", NavigationBar.TypeAt(types, caret)!.Name);
        Assert.Equal("Second", NavigationBar.TypeAt(types, outline[^1].End + 1)!.Name);
        Assert.Null(NavigationBar.TypeAt([], 0));
        Assert.Null(NavigationBar.MemberAt(NavigationBar.Members(outline, types[0]), caret));
    }

    [Fact]
    public void MembersFromElsewhereComeAfterTheFilesOwnAndAreNeverTheCaretsMember()
    {
        NavigationMember Own(string name, int start) => new(name, "Method", "void", start, start + 10, 1, 1);
        NavigationMember Other(string name, string path) => new(name, "Method", "void", 0, 50, 3, 5, path, "Base");
        var ordered = NavigationBar.Order([Other("Load()", "B.cs"), Own("Save()", 20), Other("Close()", "A.cs"), Own("Apply()", 5)], byName: false);
        Assert.Equal(["Apply()", "Save()", "Close()", "Load()"], ordered.Select(member => member.Name));
        Assert.Equal("Apply()", NavigationBar.MemberAt(ordered, 7)!.Name);
        Assert.Null(NavigationBar.MemberAt([Other("Load()", "B.cs")], 10));
    }
}
