using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// The names an edit changes decide which reference counts are counted again. These edits are applied the way the worker applies a
/// keystroke (one change to the previous text, parsed again incrementally) and each answer is compared with counting both whole trees.
/// </summary>
public sealed class PerfPassChangedNamesTests
{
    private static readonly string[] Sources =
    [
        """""
        using System;
        using System.Collections.Generic;

        namespace Shop.Orders;

        /// <summary>An order with <see cref="Line"/> items and a <paramref name="total"/>.</summary>
        /// <param name="total">The total.</param>
        public sealed class Order
        {
            private readonly List<Line> _lines = new();
            public decimal Total { get; private set; }

            /// <summary>Adds <see cref="Line"/> to the <c>order</c>.</summary>
            public void Add(Line line)
            {
                _lines.Add(line);
                Total += line.Price * line.Quantity; // running total
                var text = $"{line.Name}: {line.Price:0.00} x {line.Quantity}";
                Console.WriteLine(text);
            }

            /* A block comment with Order and Line in it. */
            public IEnumerable<string> Names() { foreach (var line in _lines) yield return line.Name; }
        }

        public sealed record Line(string Name, decimal Price, int Quantity);
        """"",
        """""
        #define TRACE_ORDERS
        using System.Linq;
        namespace Shop;

        #region Services
        internal static class Pricing
        {
        #if TRACE_ORDERS
            public static int Traced(int value) => value + 1;
        #else
            public static int Traced(int count) => count;
        #endif
            public static int Sum(params int[] values) => values.Sum();
            public static string Quote(string name) => @"""" + name + @"""";
            public static string Raw() => """
                raw text with Pricing and Sum
                """;
            public static int @class(int @int) => @int * 2;
            public static int \u0061lpha = 1;
            public static T First<T>(T[] items) where T : class => items[0];
        }
        #endregion
        """"",
        """""
        namespace Shop.Views;

        public partial class MainViewModel
        {
            private int _count;
            public event System.EventHandler? Changed;
            public int Count
            {
                get => _count;
                set { if (_count == value) return; _count = value; Changed?.Invoke(this, System.EventArgs.Empty); }
            }
            public void Reset() => Count = 0;
            public System.Func<int, int> Twice = x => x * 2;
            private static void Local()
            {
                int Inner(int y) => y + 1;
                var query = from n in new[] { 1, 2, 3 } where n > 1 select Inner(n);
                switch (query.Count()) { case 1: break; default: goto end; }
                end:;
            }
        }
        """"",
        """""
        // A file that is mostly comments and documentation.
        /// <summary>
        /// Documentation for <see cref="Catalog.Describe(int)"/> and <typeparamref name="TKey"/>.
        /// </summary>
        public class Catalog<TKey>
        {
            /// <summary>Entry <paramref name="index"/>.</summary>
            public string Describe(int index) => index.ToString();
            /// <summary>Entry <see cref="Describe"/> again.</summary>
            public string Again(int index) => Describe(index - 1);
        }
        """"",
        """""
        class Broken
        {
            void M(
            {
                var x = new List<int>(;
                if (x is { Count: > 0 } y) { }
                string s = "unterminated;
            }
        """"",
    ];

    private static readonly string[] Snippets =
    [
        "a", "Order", "_lines", "x", " ", "\n", "\r\n", "(", ")", "{", "}", ";", ".", ",", "\"", "'", "$\"{", "}\"", "@", "/*", "*/", "//",
        "///", "<see cref=\"Order\"/>", "#if DEBUG\n", "#endif\n", "#region R\n", "#endregion\n", "\"\"\"", "\\u0062", "@int",
        "int value = 0;", "Total += 1;", "var name = line.Name;", "public int Added { get; set; }\n", "private void Removed() { }\n",
        "class Nested { int Field; }\n", "/// <summary>New</summary>\n", "namespace Other;\n", "using System.Text;\n", "where T : new()",
        "=> Count;", "global::", "nameof(Total)", "typeof(Order)", "<int>", "?.", "??", "is not null", "case 2:", "goto end;",
    ];

    [Fact]
    public void ChangedNamesEqualCountingBothWholeTreesForThousandsOfEdits()
    {
        var random = new Random(20261218);
        int compared = 0;
        foreach (var source in Sources)
        {
            var text = SourceText.From(source);
            var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview));
            for (int edit = 0; edit < 450; edit++)
            {
                var change = NextChange(random, text, tree);
                // Now and then the worker has no previous text to state the change against and replaces the whole text.
                var changed = random.Next(12) == 0 ? SourceText.From(text.WithChanges(change).ToString()) : text.WithChanges(change);
                var after = tree.WithChangedText(changed);
                var beforeRoot = tree.GetRoot();
                var afterRoot = after.GetRoot();
                var expected = Oracle(beforeRoot, afterRoot).Order(StringComparer.Ordinal).ToArray();
                var actual = WorkspaceEngine.ChangedNames(beforeRoot, afterRoot).Order(StringComparer.Ordinal).ToArray();
                Assert.True(expected.SequenceEqual(actual), $"Edit {edit} ({change.Span} -> \"{change.NewText}\"): expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}]");
                compared++;
                // Keep editing the edited text, as typing does, but start again from the original when it has grown too far.
                if (changed.Length > source.Length * 3 || changed.Length < 20)
                {
                    text = SourceText.From(source);
                    tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview));
                }
                else
                {
                    text = changed;
                    tree = after;
                }
            }
        }
        Assert.True(compared >= 2000, $"Only {compared} edits were compared.");
    }

    [Theory]
    // At the very start and end of the file, and an edit that changes nothing.
    [InlineData(0, 0, "int Start;")]
    [InlineData(-1, 0, "\nclass End { }")]
    [InlineData(0, 5, "")]
    [InlineData(10, 0, "")]
    // Opening a string or a comment changes how everything after it is read.
    [InlineData(200, 0, "\"")]
    [InlineData(200, 0, "/*")]
    public void ChangedNamesEqualCountingBothWholeTreesAtTheEdges(int start, int length, string inserted)
    {
        foreach (var source in Sources)
        {
            var text = SourceText.From(source);
            var tree = CSharpSyntaxTree.ParseText(text);
            int at = start < 0 ? text.Length : Math.Min(start, text.Length);
            var change = new TextChange(new TextSpan(at, Math.Min(length, text.Length - at)), inserted);
            var after = tree.WithChangedText(text.WithChanges(change));
            Assert.Equal(Oracle(tree.GetRoot(), after.GetRoot()).Order(StringComparer.Ordinal), WorkspaceEngine.ChangedNames(tree.GetRoot(), after.GetRoot()).Order(StringComparer.Ordinal));
        }
    }

    private static TextChange NextChange(Random random, SourceText text, SyntaxTree tree)
    {
        int length = text.Length;
        int Position() => random.Next(8) switch { 0 => 0, 1 => length, _ => random.Next(length + 1) };
        switch (random.Next(7))
        {
            case 0: // Type a snippet.
                return new(new TextSpan(Position(), 0), Snippets[random.Next(Snippets.Length)]);
            case 1: // Delete a few characters, a word or a line.
            {
                int start = Position();
                return new(new TextSpan(start, Math.Min(length - start, random.Next(1, 40))), "");
            }
            case 2: // Paste several lines copied from elsewhere in the file.
            {
                int from = random.Next(length + 1), to = Math.Min(length, from + random.Next(20, 300));
                return new(new TextSpan(Position(), 0), text.ToString(TextSpan.FromBounds(from, to)));
            }
            case 3: // Type inside a string or a comment.
            {
                var inside = tree.GetRoot().DescendantTokens(descendIntoTrivia: true)
                    .Where(token => token.IsKind(SyntaxKind.StringLiteralToken) || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Select(token => token.Span)
                    .Concat(tree.GetRoot().DescendantTrivia(descendIntoTrivia: true)
                        .Where(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
                        .Select(trivia => trivia.Span))
                    .Concat(tree.GetRoot().DescendantTokens(descendIntoTrivia: true).Where(token => token.IsKind(SyntaxKind.XmlTextLiteralToken)).Select(token => token.Span))
                    .Where(span => span.Length > 1).ToArray();
                if (inside.Length == 0) goto case 0;
                var span = inside[random.Next(inside.Length)];
                int at = span.Start + random.Next(1, span.Length);
                return random.Next(2) == 0 ? new(new TextSpan(at, 0), Snippets[random.Next(Snippets.Length)]) : new(new TextSpan(at, Math.Min(span.End - at, random.Next(1, 6))), "");
            }
            case 4: // Add a declaration to a type.
            {
                var types = tree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>().Where(type => !type.OpenBraceToken.IsMissing).ToArray();
                if (types.Length == 0) goto case 0;
                var type = types[random.Next(types.Length)];
                return new(new TextSpan(type.OpenBraceToken.Span.End, 0), $"\n    public int Added{random.Next(100)} {{ get; set; }}\n    /// <summary>Doc for <see cref=\"Order\"/>.</summary>\n    void Method{random.Next(100)}(int arg) {{ arg++; }}");
            }
            case 5: // Remove a declaration.
            {
                var members = tree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MemberDeclarationSyntax>().ToArray();
                if (members.Length == 0) goto case 1;
                return new(members[random.Next(members.Length)].FullSpan, "");
            }
            default: // Replace a word with another.
            {
                int start = Position();
                return new(new TextSpan(start, Math.Min(length - start, random.Next(0, 8))), Snippets[random.Next(Snippets.Length)]);
            }
        }
    }

    /// <summary>What the worker answered before: every identifier of both whole trees, trivia included, counted.</summary>
    private static IEnumerable<string> Oracle(SyntaxNode before, SyntaxNode after)
    {
        var uses = new Dictionary<string, int>(StringComparer.Ordinal);
        void Count(SyntaxNode root, int by)
        {
            foreach (var token in root.DescendantTokens(descendIntoTrivia: true))
                if (token.IsKind(SyntaxKind.IdentifierToken)) uses[token.ValueText] = uses.GetValueOrDefault(token.ValueText) + by;
        }
        Count(before, 1);
        Count(after, -1);
        return uses.Where(pair => pair.Value != 0).Select(pair => pair.Key);
    }
}
