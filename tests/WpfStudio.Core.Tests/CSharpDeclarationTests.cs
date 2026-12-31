using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

/// <summary>Which declarations the editor leaves room above. That these are the worker's own is checked in LensDeclarationTests.</summary>
public sealed class CSharpDeclarationTests
{
    /// <summary>The lines the declarations start on, each marked in the source with a trailing <c>//+</c>.</summary>
    private static void AssertMarked(string source)
    {
        // The literal's line endings are whatever this file was checked out with, so both are tried.
        foreach (var text in new[] { source.ReplaceLineEndings("\n"), source.ReplaceLineEndings("\r\n") })
        {
            var expected = text.Split('\n').Select((line, index) => (line, index)).Where(item => item.line.TrimEnd().EndsWith("//+", StringComparison.Ordinal)).Select(item => item.line.Trim());
            var found = CSharpDeclarations.Find(text);
            Assert.Equal(expected, found.Select(start => text[start..].Split('\n')[0].Trim()));
            Assert.All(found, start => Assert.True(start == 0 || char.IsWhiteSpace(text[start - 1]), "A declaration starts at its first token."));
        }
    }

    [Fact]
    public void ADeclarationEndsAfterItsLastBraceOrSemicolon()
    {
        const string Text = """
            namespace App
            {
                class Outer
                {
                    int Size { get; set; } = 3;
                    enum Kind { A }
                    class Inner { void Run() { } }
                    int Twice => 2 * Size;
                }
                delegate void Handler();
            }
            """;
        var found = CSharpDeclarations.FindSpans(Text).Select(span => Text[span.Start..span.End]).ToArray();
        Assert.Equal(["int Size { get; set; } = 3;", "enum Kind { A }", "class Inner { void Run() { } }", "void Run() { }", "int Twice => 2 * Size;", "delegate void Handler();"], found[1..]);
        Assert.StartsWith("class Outer", found[0], StringComparison.Ordinal);
        Assert.EndsWith("Size;\n    }", found[0].ReplaceLineEndings("\n"), StringComparison.Ordinal);

        // Without its brace, or when the limit comes first, a type goes on to the end.
        const string Open = "class Outer { void Run() { }";
        Assert.Equal([(0, Open.Length), (14, Open.Length)], CSharpDeclarations.FindSpans(Open));
        Assert.Equal([(0, Open.Length)], CSharpDeclarations.FindSpans(Open, 1));
    }

    [Fact]
    public void TypesAndTheirMembersAreFound() => AssertMarked("""
        using System;
        [assembly: CLSCompliant(false)]
        namespace App;

        /// <summary>class NotThis { }</summary>
        [Serializable]//+
        public sealed partial class Customer<T>(string name, (int X, int Y) at) : Base(name), IComparable<T> where T : class, new()
        {
            private readonly int _count = 3, _other;
            private Dictionary<string, List<int>> _map = new() { ["{"] = [1, 2] };
            public const string Brace = "}";
            public event EventHandler? Changed;
            public event EventHandler Saved { add { } remove { } } //+
            public Customer() : this("", (0, 0)) { } //+
            ~Customer() { }
            public string Name { get; set; } = "{ } ;"; //+
            public int Total => _count switch { 3 => 1, _ => 2 }; //+
            public required (int A, int B) Pair { get; init; } = (1, 2); //+
            public int this[int index] => index;
            [Obsolete("Use { Name }")] //+
            public async Task<(int, string)> LoadAsync<TKey>(TKey key, Func<int, int> map = null!) where TKey : notnull
            {
                void Local() { }
                var text = $"{(_count > 1 ? ")" : "}")} {{ {Name:N2}";
                return (1, text);
            }
            (int, int) Tuple() => (1, 2); //+
            void IDisposable.Dispose() { } //+
            public static bool operator >=(Customer<T> a, Customer<T> b) { return true; }
            public static bool operator <=(Customer<T> a, Customer<T> b) => false;
            public static implicit operator (int, int)(Customer<T> value) => (0, 0);
            public delegate void Handler(object sender); //+
            private unsafe delegate*<int, void> _pointer;
            public enum Kind { A, B = 2 } //+
            public record struct Point(int X, int Y); //+
            public void AfterEverything() { } //+
        }
        internal interface IThing { //+
            int Size { get; } //+
            void Run(); //+
        }
        public record Order(int Id); //+
        """);

    [Fact]
    public void FieldsCountWhenTheToolkitMakesPropertiesOfThem() => AssertMarked("""
        class Model //+
        {
            [ObservableProperty] private string _title = ""; //+
            [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] //+
            private Dictionary<string, int> _map = new Dictionary<string, int>();
            [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] //+
            [property: JsonIgnore]
            private int _number;
            [ObservableProperty] private int _a, _b;
            [ObservableProperty] private int _c = 1, _d = 2;
            [Obsolete(nameof(ObservableProperty))] private int _plain;
            [ObservableProperty] public partial string Name { get; set; } //+
        }
        """);

    [Fact]
    public void StatementsOutsideTypesAreNotDeclarations() => AssertMarked("""
        #!/usr/bin/env dotnet
        using static System.Math;
        var builder = App.Create(args);
        builder.Map("/", (int id) => { return new { Id = id }; });
        if (args.Length > 0) { Run(); } else { return; }
        foreach (var item in args) { class_(item); }
        static void Run() { }
        void class_(string text) { }

        namespace Outer.Inner
        {
            static class Extensions //+
            {
                extension(string text)
                {
                    public int Size => text.Length; //+
                }
                public static void After(this string text) { } //+
            }
        }
        """);

    [Fact]
    public void StringsCommentsAndDisabledCodeHideTheirBraces() => AssertMarked(""""
        class Literals //+
        {
            string _raw = """ { "a": 1 """;
            string _interpolated = $$""" { {{string.Join("}", [1])}} } """;
            string _path = @"C:\{dir}\";
            string _quoted = $@"say ""{Name("}")}"" {{";
            string _nested = $"{string.Join(", ", Items.Select(item => $"({item}"))}";
            string _commented = $"{Size /* } " */} {{";
            string _commentedLine = $"""
                {Size // } {
                } and more
                """;
            char _brace = '{', _quote = '\'';
            /* } class Hidden { */
            void A() { } //+
        #if NETFRAMEWORK
            void Old() {
        #elif DEBUG
            void B() { //+
        #else
            void Other() {
        #endif
            }
        #if !NETFRAMEWORK
            void C() { } //+
        #if false
            } }
        #endif
        #endif
            void D() { } //+
        }
        """");

    [Theory]
    [InlineData("", 0)]
    [InlineData("class", 1)]
    [InlineData("class C", 1)]
    [InlineData("class C { void", 1)]
    [InlineData("class C { void M(", 1)]
    [InlineData("class C { [", 1)]
    [InlineData("class C { string s = \"", 1)]
    [InlineData("class C { string s = $\"{", 1)]
    [InlineData("class C { string s = \"\"\"", 1)]
    [InlineData("class C { int operator", 1)]
    [InlineData("class C { Dictionary<", 1)]
    [InlineData("}\n}\nclass C { }", 1)]
    [InlineData("#if", 0)]
    [InlineData("#if false\nclass C { }", 0)]
    [InlineData("/*", 0)]
    [InlineData("@", 0)]
    public void IncompleteCodeEndsTheSearchWithoutAFault(string text, int found) => Assert.Equal(found, CSharpDeclarations.Find(text).Count);

    [Fact]
    public void NoMoreAreFoundThanAskedFor()
    {
        var text = "class C\n{\n" + string.Concat(Enumerable.Range(0, 10).Select(index => $"    void M{index}() {{ }}\n")) + "}\n";
        Assert.Equal(11, CSharpDeclarations.Find(text).Count);
        Assert.Equal([0, text.IndexOf("void M0", StringComparison.Ordinal)], CSharpDeclarations.Find(text, 2));
    }
}
