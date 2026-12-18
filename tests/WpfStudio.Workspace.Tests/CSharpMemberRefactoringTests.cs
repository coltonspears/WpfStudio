using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using Kinds = WpfStudio.Contracts.MemberRefactoringKinds;
using Options = WpfStudio.Contracts.MemberRefactoringOptions;

namespace WpfStudio.Workspace.Tests;

public sealed class CSharpMemberRefactoringTests
{
    // ------------------------------------------------------------------ Where they apply

    [Theory]
    [InlineData("class $$Person { private string _name = \"\"; void M() { } }")]
    [InlineData("class Person { private string $$_name = \"\"; void M() { } }")]
    [InlineData("class Person { private string _name = \"\"; void $$M() { } }")]
    public async Task OffersOnTheHeaderAndOnMemberDeclarations(string source)
    {
        using var fixture = RoslynFixture.Create(source);
        var offers = await CSharpMemberRefactorings.GetOffersAsync(fixture.Document, fixture.Position);
        Assert.Contains(offers, offer => offer.Kind == Kinds.Constructor);
    }

    [Theory]
    [InlineData("class Person { private string _name = \"\"; void M() { $$var x = 1; } }")]
    [InlineData("class Person { private string _name = \"\"; int P => $$1; }")]
    [InlineData("class Person { private string _name = \"\";\n$$\n void M() { } }")]
    [InlineData("$$using System; class Person { private string _name = \"\"; }")]
    public async Task OffersNothingInBodiesBetweenMembersOrOutsideTypes(string source)
    {
        using var fixture = RoslynFixture.Create(source);
        Assert.Empty(await CSharpMemberRefactorings.GetOffersAsync(fixture.Document, fixture.Position));
    }

    [Fact]
    public async Task ATypeWithNoMembersToChooseOffersNothing()
    {
        using var fixture = RoslynFixture.Create("sealed class $$Empty { private static int s_count; private const int Limit = 2; }");
        var offers = await CSharpMemberRefactorings.GetOffersAsync(fixture.Document, fixture.Position);
        Assert.DoesNotContain(offers, offer => offer.Kind is Kinds.Constructor or Kinds.Equality or Kinds.ExtractInterface or Kinds.PullUp);
    }

    // ------------------------------------------------------------------ Generate constructor

    [Fact]
    public async Task GeneratesAConstructorFromTheTickedMembers()
    {
        using var fixture = RoslynFixture.Create("""
            namespace Demo;
            public class $$Person
            {
                private readonly string _name;
                private int count = 3;
                public int Age { get; set; }
                public string Id { get; }
                public int Twice => Age * 2;
                public static int Instances { get; set; }
            }
            """);
        var offer = await OfferAsync(fixture, Kinds.Constructor);
        Assert.Equal(["_name", "count", "Age", "Id"], offer.Members.Select(member => member.Name));
        Assert.False(offer.Members.Single(member => member.Name == "count").IsChecked);
        var (text, edit) = await ApplyAsync(fixture, offer);
        Assert.Contains("public Person(string name, int age, string id)", text, StringComparison.Ordinal);
        Assert.Contains("_name = name;", text, StringComparison.Ordinal);
        Assert.Contains("Age = age;", text, StringComparison.Ordinal);
        Assert.Contains("Id = id;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ThrowIfNull", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task NullChecksCoverOnlyNonNullableReferenceTypes()
    {
        using var fixture = RoslynFixture.Create("class $$Order { private readonly string _customer; private readonly string? _note; private readonly int _lines; }");
        var offer = await OfferAsync(fixture, Kinds.Constructor);
        var (text, edit) = await ApplyAsync(fixture, offer, options: [Options.NullChecks]);
        Assert.Contains("ArgumentNullException.ThrowIfNull(customer);", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ThrowIfNull(note)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ThrowIfNull(lines)", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task AMemberNamedLikeItsParameterIsAssignedThroughThis()
    {
        using var fixture = RoslynFixture.Create("struct $$Size { private int width; private int height; }");
        var (text, edit) = await ApplyAsync(fixture, await OfferAsync(fixture, Kinds.Constructor));
        Assert.Contains("this.width = width;", text, StringComparison.Ordinal);
        Assert.Contains("public Size(int width, int height)", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task GenericAbstractAndNestedTypesGetFittingConstructors()
    {
        using var fixture = RoslynFixture.Create("""
            class Outer
            {
                public abstract class $$Box<T> where T : notnull
                {
                    public T Value { get; }
                    public System.Collections.Generic.List<T> Items { get; set; } = new();
                }
            }
            """);
        var (text, edit) = await ApplyAsync(fixture, await OfferAsync(fixture, Kinds.Constructor));
        Assert.Contains("protected Box(T value)", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task APartialTypeOffersTheMembersOfEveryPart()
    {
        using var fixture = RoslynFixture.Create("partial class $$Customer { public string Name { get; set; } = \"\"; }", "partial class Customer { public int Rank { get; set; } }");
        var offer = await OfferAsync(fixture, Kinds.Constructor);
        Assert.Equal(["Name", "Rank"], offer.Members.Select(member => member.Name));
        var (text, edit) = await ApplyAsync(fixture, offer, members: offer.Members.Select(member => member.Id).ToArray());
        Assert.Contains("public Customer(string name, int rank)", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task AnExistingConstructorWithTheSameParametersIsRefused()
    {
        using var fixture = RoslynFixture.Create("class $$Point { private int _x; public Point(int x) { _x = x; } }");
        var offer = await OfferAsync(fixture, Kinds.Constructor);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(fixture, offer));
        Assert.Contains("already has a constructor", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecordsWithAPrimaryConstructorAreNotOfferedOne()
    {
        using var positional = RoslynFixture.Create("record $$Money(decimal Amount) { public string Currency { get; init; } = \"EUR\"; }");
        Assert.DoesNotContain(await CSharpMemberRefactorings.GetOffersAsync(positional.Document, positional.Position), offer => offer.Kind == Kinds.Constructor);
        using var nominal = RoslynFixture.Create("record $$Money { public decimal Amount { get; init; } }");
        var (text, edit) = await ApplyAsync(nominal, await OfferAsync(nominal, Kinds.Constructor));
        Assert.Contains("public Money(decimal amount)", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    // ------------------------------------------------------------------ Generate Equals and GetHashCode

    [Fact]
    public async Task GeneratedEqualityComparesTheChosenMembers()
    {
        using var fixture = RoslynFixture.Create("""
            namespace Demo;
            public class $$Line
            {
                public Line(string name, int[] points, double length) { Name = name; Points = points; Length = length; }
                public string Name { get; }
                public int[] Points { get; }
                public double Length { get; }
                public string Label => Name + Length;
            }
            """);
        var offer = await OfferAsync(fixture, Kinds.Equality);
        Assert.False(offer.Members.Single(member => member.Name == "Label").IsChecked);
        var (text, edit) = await ApplyAsync(fixture, offer, options: [Options.Equatable, Options.Operators]);
        Assert.Contains("IEquatable<Line>", text, StringComparison.Ordinal);
        Assert.Contains("public override bool Equals(object? obj)", text, StringComparison.Ordinal);
        Assert.Contains("public bool Equals(Line? other)", text, StringComparison.Ordinal);
        Assert.Contains("HashCode.Combine(Name, Points, Length)", text, StringComparison.Ordinal);
        Assert.Contains("operator ==", text, StringComparison.Ordinal);

        var assembly = await LoadAsync(edit.Solution);
        var type = assembly.GetType("Demo.Line")!;
        var points = new[] { 1, 2 };
        object Create(string name, double length) => Activator.CreateInstance(type, name, points, length)!;
        Assert.True(Create("a", 1).Equals(Create("a", 1)));
        Assert.False(Create("a", 1).Equals(Create("b", 1)));
        Assert.False(Create("a", 1).Equals(null));
        Assert.Equal(Create("a", 2).GetHashCode(), Create("a", 2).GetHashCode());
        var equals = type.GetMethod("op_Equality")!;
        Assert.True((bool)equals.Invoke(null, [Create("a", 1), Create("a", 1)])!);
        Assert.True((bool)equals.Invoke(null, [null, null])!);
    }

    [Fact]
    public async Task StructEqualityWithManyMembersUsesAHashCodeBuilder()
    {
        var fields = string.Join(" ", Enumerable.Range(1, 9).Select(i => $"public int F{i};"));
        using var fixture = RoslynFixture.Create("struct $$Wide { " + fields + " }");
        var offer = await OfferAsync(fixture, Kinds.Equality);
        var (text, edit) = await ApplyAsync(fixture, offer, options: [Options.Equatable, Options.Operators]);
        Assert.Contains("public bool Equals(Wide other)", text, StringComparison.Ordinal);
        Assert.Contains("hash.Add(F9);", text, StringComparison.Ordinal);
        Assert.Contains("left.Equals(right)", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task EqualityWithoutIEquatableUsesAPatternAndIncludesTheBase()
    {
        using var fixture = RoslynFixture.Create("""
            class Shape { public int Id; public override bool Equals(object? obj) => obj is Shape s && s.Id == Id; public override int GetHashCode() => Id; }
            class $$Circle<T> : Shape { public T? Tag; public double Radius; }
            """);
        var (text, edit) = await ApplyAsync(fixture, await OfferAsync(fixture, Kinds.Equality), options: []);
        Assert.Contains("obj is Circle<T> other && base.Equals(obj)", text, StringComparison.Ordinal);
        Assert.Contains("EqualityComparer<T?>.Default.Equals(Tag, other.Tag)", text, StringComparison.Ordinal);
        Assert.Contains("HashCode.Combine(base.GetHashCode(), Tag, Radius)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("IEquatable", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task FloatingPointMembersCompareSoNaNEqualsItself()
    {
        using var fixture = RoslynFixture.Create("""
            namespace Demo;
            public class $$Reading
            {
                public Reading(double value, float ratio, double? limit, float? scale, decimal price, int count) { Value = value; Ratio = ratio; Limit = limit; Scale = scale; Price = price; Count = count; }
                public double Value { get; }
                public float Ratio { get; }
                public double? Limit { get; }
                public float? Scale { get; }
                public decimal Price { get; }
                public int Count { get; }
            }
            """);
        var (text, edit) = await ApplyAsync(fixture, await OfferAsync(fixture, Kinds.Equality), options: [Options.Equatable]);
        Assert.Contains("Count == other.Count", text, StringComparison.Ordinal);
        Assert.Contains("Price == other.Price", text, StringComparison.Ordinal);

        var type = (await LoadAsync(edit.Solution)).GetType("Demo.Reading")!;
        object Create(double value, float ratio, double? limit, float? scale, decimal price = 1.5m) => Activator.CreateInstance(type, value, ratio, limit, scale, price, 2)!;
        var nan = Create(double.NaN, float.NaN, double.NaN, float.NaN);
        Assert.True(nan.Equals(nan));
        Assert.True(nan.Equals(Create(double.NaN, float.NaN, double.NaN, float.NaN)));
        Assert.Equal(nan.GetHashCode(), Create(double.NaN, float.NaN, double.NaN, float.NaN).GetHashCode());
        Assert.Contains(Create(double.NaN, float.NaN, double.NaN, float.NaN), new HashSet<object> { nan });
        Assert.False(nan.Equals(Create(1, float.NaN, double.NaN, float.NaN)));
        Assert.False(Create(1, 2, null, null).Equals(Create(1, 2, 3, null)));
        Assert.True(Create(1, 2, null, null).Equals(Create(1, 2, null, null)));
        Assert.True(Create(1, 2, 3, 4, 1.0m).Equals(Create(1, 2, 3, 4, 1.00m)));
        Assert.Equal(Create(1, 2, 3, 4, 1.0m).GetHashCode(), Create(1, 2, 3, 4, 1.00m).GetHashCode());
        Assert.DoesNotContain("Value == other.Value", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Limit == other.Limit", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("record $$Money(decimal Amount);")]
    [InlineData("class $$Money { public decimal Amount; public override bool Equals(object? obj) => false; }")]
    [InlineData("class $$Money { public decimal Amount; public override int GetHashCode() => 0; }")]
    [InlineData("class $$Money { public decimal Amount; public string Currency = \"\"; public bool Equals(Money? other) => other is not null && other.Amount == Amount; }")]
    [InlineData("struct $$Money : System.IEquatable<Money> { public decimal Amount; public string Currency; public bool Equals(Money other) => other.Amount == Amount; }")]
    [InlineData("class $$Money : System.IEquatable<Money> { public decimal Amount; bool System.IEquatable<Money>.Equals(Money? other) => other?.Amount == Amount; }")]
    public async Task EqualityIsNotOfferedWhereItAlreadyExists(string source)
    {
        using var fixture = RoslynFixture.Create(source);
        Assert.DoesNotContain(await CSharpMemberRefactorings.GetOffersAsync(fixture.Document, fixture.Position), offer => offer.Kind == Kinds.Equality);
    }

    // ------------------------------------------------------------------ Generate overrides

    [Fact]
    public async Task GeneratesOverridesThatCallTheBaseOrThrow()
    {
        using var fixture = RoslynFixture.Create("""
            using System.Collections.Generic;
            abstract class Animal
            {
                public abstract string Sound(int times, out bool loud);
                public virtual string Name { get; protected set; } = "";
                public virtual T? Find<T>(IList<T> items) where T : class => null;
                public virtual int this[int index] => index;
                public sealed override string ToString() => Name;
            }
            class Mammal : Animal { public override string Sound(int times, out bool loud) { loud = false; return ""; } }
            class $$Dog : Mammal { }
            """);
        var offer = await OfferAsync(fixture, Kinds.Overrides);
        var names = offer.Members.Select(member => member.Name).ToArray();
        Assert.Contains("Sound", names);
        Assert.Contains("Name", names);
        Assert.Contains("Find", names);
        Assert.Contains("this[]", names);
        Assert.Contains("Equals", names);
        Assert.DoesNotContain("ToString", names);
        Assert.Single(names, name => name == "Sound");
        var (text, edit) = await ApplyAsync(fixture, offer, members: offer.Members.Select(member => member.Id).ToArray());
        Assert.Contains("public override string Sound(int times, out bool loud)", text, StringComparison.Ordinal);
        Assert.Contains("return base.Sound(times, out loud);", text, StringComparison.Ordinal);
        Assert.Contains("protected set", text, StringComparison.Ordinal);
        Assert.Contains("return base.Find(items);", text, StringComparison.Ordinal);
        Assert.Contains("return base[index];", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task AbstractMembersStartTickedAndThrow()
    {
        using var fixture = RoslynFixture.Create("abstract class Base { public abstract int Count { get; init; } protected abstract void Run(); } class $$Job : Base { }");
        var offer = await OfferAsync(fixture, Kinds.Overrides);
        Assert.All(offer.Members.Where(member => member.Name is "Count" or "Run"), member => Assert.True(member.IsChecked));
        Assert.All(offer.Members.Where(member => member.Name is not ("Count" or "Run")), member => Assert.False(member.IsChecked));
        var (text, edit) = await ApplyAsync(fixture, offer);
        Assert.Contains("protected override void Run()", text, StringComparison.Ordinal);
        Assert.Contains("init", text, StringComparison.Ordinal);
        Assert.Contains("NotImplementedException", text, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    // ------------------------------------------------------------------ Extract interface

    [Fact]
    public async Task ExtractsAnInterfaceToANewFileBesideTheType()
    {
        using var fixture = RoslynFixture.Create("""
            using System;
            using System.Text;
            namespace Demo.Orders;
            public class $$OrderService
            {
                public string Name { get; private set; } = "";
                public int this[int index] => index;
                public event EventHandler? Changed;
                public DateTime Due(int days) => DateTime.Today.AddDays(days);
                private void Hidden() { }
                public static void Shared() { }
            }
            """);
        var offer = await OfferAsync(fixture, Kinds.ExtractInterface);
        Assert.Equal("IOrderService", offer.SuggestedName);
        Assert.Equal(["Name", "this[]", "Changed", "Due"], offer.Members.Select(member => member.Name));
        var (text, edit) = await ApplyAsync(fixture, offer);
        Assert.Contains("public class OrderService : IOrderService", text, StringComparison.Ordinal);
        var added = Assert.Single(edit.Solution.GetChanges(fixture.Solution).GetProjectChanges().SelectMany(project => project.GetAddedDocuments()));
        var file = edit.Solution.GetDocument(added)!;
        Assert.Equal("IOrderService.cs", Path.GetFileName(file.FilePath));
        var interfaceText = (await file.GetTextAsync()).ToString();
        Assert.Contains("namespace Demo.Orders;", interfaceText, StringComparison.Ordinal);
        Assert.Contains("public interface IOrderService", interfaceText, StringComparison.Ordinal);
        Assert.Contains("string Name { get; }", interfaceText, StringComparison.Ordinal);
        Assert.Contains("DateTime Due(int days);", interfaceText, StringComparison.Ordinal);
        Assert.Contains("using System;", interfaceText, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Text", interfaceText, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden", interfaceText, StringComparison.Ordinal);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task ExtractsAGenericNestedTypesInterfaceIntoTheSameFile()
    {
        using var fixture = RoslynFixture.Create("""
            namespace Demo
            {
                class Outer
                {
                    private class $$Store<T> where T : class
                    {
                        public T? Find(string key) => null;
                        public void Save(T item) { }
                    }
                }
            }
            """);
        var offer = await OfferAsync(fixture, Kinds.ExtractInterface);
        var (text, edit) = await ApplyAsync(fixture, offer, options: [], name: "IStore");
        Assert.Contains("internal interface IStore<T> where T : class", text, StringComparison.Ordinal);
        Assert.Contains("private class Store<T> : IStore<T> where T : class", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("interface IStore", StringComparison.Ordinal) < text.IndexOf("class Outer", StringComparison.Ordinal));
        Assert.Empty(edit.Solution.GetChanges(fixture.Solution).GetProjectChanges().SelectMany(project => project.GetAddedDocuments()));
        await AssertCompilesAsync(edit.Solution);
    }

    [Theory]
    [InlineData("namespace Demo;\n", false)]
    [InlineData("namespace Demo\n{\n", false)]
    [InlineData("", false)]
    [InlineData("namespace Demo;\n", true)]
    [InlineData("namespace Demo\n{\n", true)]
    public async Task ExtractsATopLevelTypesInterfaceIntoTheSameFile(string opening, bool nested)
    {
        var closing = opening.Contains('{', StringComparison.Ordinal) ? "\n}" : "";
        var type = "public class $$Store\n{\n    public int Count => 0;\n    public void Save(string item) { }\n}";
        using var fixture = RoslynFixture.Create(opening + (nested ? "public class Outer\n{\n" + type + "\n}" : type) + closing);
        var offer = await OfferAsync(fixture, Kinds.ExtractInterface);
        var (text, edit) = await ApplyAsync(fixture, offer, options: [], name: "IStore");
        Assert.Contains("public interface IStore", text, StringComparison.Ordinal);
        Assert.Contains("public class Store : IStore", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("interface IStore", StringComparison.Ordinal) < text.IndexOf("class Store", StringComparison.Ordinal));
        Assert.Empty(edit.Solution.GetChanges(fixture.Solution).GetProjectChanges().SelectMany(project => project.GetAddedDocuments()));
        await AssertCompilesAsync(edit.Solution);
    }

    [Theory]
    [InlineData("IExisting")]
    [InlineData("not a name")]
    [InlineData("class")]
    public async Task ExtractInterfaceRefusesNamesThatCannotBeUsed(string name)
    {
        using var fixture = RoslynFixture.Create("interface IExisting { } public class $$Thing { public void Run() { } }");
        var offer = await OfferAsync(fixture, Kinds.ExtractInterface);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(fixture, offer, options: [], name: name));
    }

    // ------------------------------------------------------------------ Pull members up

    [Fact]
    public async Task PullsAMemberUpToABaseClassInAnotherFile()
    {
        using var fixture = RoslynFixture.Create("""
            using System.Text;
            namespace Demo;
            class Report : ReportBase
            {
                private readonly StringBuilder _text = new();
                public string $$Render() => Format(_text);
                private static string Format(StringBuilder text) => text.ToString();
            }
            """, """
            namespace Demo;
            class ReportBase { }
            """);
        var offer = await OfferAsync(fixture, Kinds.PullUp);
        Assert.Equal("ReportBase", Assert.Single(offer.Destinations!).Name);
        Assert.Equal(["Render"], offer.Members.Where(member => member.IsChecked).Select(member => member.Name));
        var (text, edit) = await ApplyAsync(fixture, offer, members: offer.Members.Select(member => member.Id).ToArray(), options: []);
        Assert.DoesNotContain("Render", text, StringComparison.Ordinal);
        var baseText = await TextOfAsync(edit.Solution, "ReportBase");
        Assert.Contains("using System.Text;", baseText, StringComparison.Ordinal);
        Assert.Contains("protected readonly StringBuilder _text", baseText, StringComparison.Ordinal);
        Assert.Contains("protected static string Format(StringBuilder text)", baseText, StringComparison.Ordinal);
        Assert.Contains("public string Render()", baseText, StringComparison.Ordinal);
        Assert.Empty(edit.Warnings);
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task MakingPulledMembersAbstractOverridesThemHere()
    {
        using var fixture = RoslynFixture.Create("class Base { } class Derived : Base { public int $$Size { get; set; } public void Draw() { } }");
        var offer = await OfferAsync(fixture, Kinds.PullUp);
        var (text, edit) = await ApplyAsync(fixture, offer, members: offer.Members.Select(member => member.Id).ToArray(), options: [Options.MakeAbstract]);
        Assert.Contains("abstract class Base", text, StringComparison.Ordinal);
        Assert.Contains("public abstract int Size { get; set; }", text, StringComparison.Ordinal);
        Assert.Contains("public abstract void Draw();", text, StringComparison.Ordinal);
        Assert.Contains("public override int Size { get; set; }", text, StringComparison.Ordinal);
        Assert.Contains("public override void Draw()", text, StringComparison.Ordinal);
        Assert.Contains(edit.Warnings, warning => warning.Contains("becomes abstract", StringComparison.Ordinal));
        await AssertCompilesAsync(edit.Solution);
    }

    [Fact]
    public async Task PullingUpToAnInterfaceDeclaresTheMemberThereAndNamesOtherImplementers()
    {
        using var fixture = RoslynFixture.Create("""
            interface IShape { double Area { get; } }
            class Square : IShape { public double Area => 4; public double $$Perimeter(int sides) => sides * 2; private int _hidden; }
            class Circle : IShape { public double Area => 3; }
            """);
        var offer = await OfferAsync(fixture, Kinds.PullUp);
        var destination = Assert.Single(offer.Destinations!);
        Assert.Equal("Interface", destination.Kind);
        var (text, edit) = await ApplyAsync(fixture, offer, options: []);
        Assert.Contains("double Perimeter(int sides);", text, StringComparison.Ordinal);
        Assert.Contains("public double Perimeter(int sides) => sides * 2;", text, StringComparison.Ordinal);
        Assert.Contains(edit.Warnings, warning => warning.Contains("Circle", StringComparison.Ordinal));
        Assert.Contains(edit.Warnings, warning => warning.Contains("new error", StringComparison.Ordinal));

        var field = offer.Members.Single(member => member.Name == "_hidden");
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(fixture, offer, members: [field.Id], options: []));
    }

    [Fact]
    public async Task ATypeWithoutBasesInTheSolutionHasNothingToPullUpTo()
    {
        using var fixture = RoslynFixture.Create("class $$Plain : System.Collections.Generic.List<int> { public void Run() { } }");
        Assert.DoesNotContain(await CSharpMemberRefactorings.GetOffersAsync(fixture.Document, fixture.Position), offer => offer.Kind == Kinds.PullUp);
    }

    [Fact]
    public async Task MembersThatChangedMeanwhileAreRefused()
    {
        using var fixture = RoslynFixture.Create("class $$Point { private int _x; private int _y; }");
        var offer = await OfferAsync(fixture, Kinds.Constructor);
        var stale = new ApplyMemberRefactoringRequest(fixture.Document.FilePath!, fixture.Position, 0, Kinds.Constructor, ["F:Point._z"], []);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpMemberRefactorings.ApplyAsync(fixture.Document, stale));
        var none = stale with { Members = [] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpMemberRefactorings.ApplyAsync(fixture.Document, none));
        Assert.Equal(2, offer.Members.Count);
    }

    // ------------------------------------------------------------------ Helpers

    private static async Task<MemberRefactoringOffer> OfferAsync(RoslynFixture fixture, string kind) =>
        Assert.Single(await CSharpMemberRefactorings.GetOffersAsync(fixture.Document, fixture.Position), offer => offer.Kind == kind);

    /// <summary>Applies an offer with its defaults, or with the members, options and name given; returns the caret document's new text.</summary>
    private static async Task<(string Text, MemberRefactoringEdit Edit)> ApplyAsync(RoslynFixture fixture, MemberRefactoringOffer offer,
        IReadOnlyList<string>? members = null, IReadOnlyList<string>? options = null, string? name = null)
    {
        var request = new ApplyMemberRefactoringRequest(fixture.Document.FilePath!, fixture.Position, 0, offer.Kind,
            members ?? offer.Members.Where(member => member.IsChecked).Select(member => member.Id).ToArray(),
            options ?? offer.Options.Where(option => option.IsChecked).Select(option => option.Id).ToArray(),
            name ?? offer.SuggestedName, offer.Destinations?.FirstOrDefault()?.Id);
        var edit = await CSharpMemberRefactorings.ApplyAsync(fixture.Document, request);
        return ((await edit.Solution.GetDocument(fixture.Document.Id)!.GetTextAsync()).ToString(), edit);
    }

    private static async Task<string> TextOfAsync(Solution solution, string content)
    {
        foreach (var document in solution.Projects.SelectMany(project => project.Documents))
        {
            var text = (await document.GetTextAsync()).ToString();
            if (text.Contains("class " + content, StringComparison.Ordinal)) return text;
        }
        throw new InvalidOperationException(content + " is in no document.");
    }

    private static async Task<Compilation> AssertCompilesAsync(Solution solution)
    {
        var compilation = (await solution.Projects.Single().GetCompilationAsync())!;
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        var texts = string.Join("\n----\n", await Task.WhenAll(solution.Projects.Single().Documents.Select(async document => (await document.GetTextAsync()).ToString())));
        Assert.True(errors.Length == 0, string.Join("\n", errors.Select(error => error.ToString())) + "\n" + texts);
        return compilation;
    }

    private static async Task<Assembly> LoadAsync(Solution solution)
    {
        var compilation = await AssertCompilesAsync(solution);
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success);
        stream.Position = 0;
        return new AssemblyLoadContext(null, isCollectible: true).LoadFromStream(stream);
    }
}
