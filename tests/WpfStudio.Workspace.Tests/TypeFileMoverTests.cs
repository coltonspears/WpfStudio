namespace WpfStudio.Workspace.Tests;

/// <summary>Move type to its own file: what the new file holds, what the old one keeps, and when the move is refused.</summary>
public sealed class TypeFileMoverTests
{
    private static async Task<TypeFileMovePlan> MoveAsync(string source, string file = "Source.cs", IReadOnlyDictionary<string, string>? existing = null)
    {
        var position = source.IndexOf("$$", StringComparison.Ordinal);
        source = source.Replace("$$", "", StringComparison.Ordinal);
        using var fixture = new TypeFileFixture();
        var project = fixture.Project("App");
        var document = fixture.File(project, file, source);
        return await TypeFileMover.PlanAsync(document, position, path => existing?.GetValueOrDefault(Path.GetFileName(path)));
    }

    /// <summary>
    /// The raw string literals here are written with LF line endings, whatever the checkout turned them into: a CRLF checkout on
    /// Windows makes them CRLF. CRLF sources have tests of their own, written with explicit "\r\n".
    /// </summary>
    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    /// <summary>Every line break of <paramref name="text"/> is <paramref name="eol"/>: no lone LF in a CRLF file, no CRLF in an LF one.</summary>
    private static void AssertEndings(string eol, string? text)
    {
        Assert.NotNull(text);
        if (eol == "\n") Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        else Assert.DoesNotContain("\n", text.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains(eol, text, StringComparison.Ordinal);
    }

    private static async Task<string> RefusedAsync(string source, string file = "Source.cs", IReadOnlyDictionary<string, string>? existing = null) =>
        (await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(source, file, existing))).Message;

    [Fact]
    public async Task AFileScopedNamespaceIsKeptAndTheUsingsAreSplitBetweenTheFiles()
    {
        var plan = await MoveAsync(Lf("""
            using System;
            using System.Text;

            namespace App;

            public class Customer
            {
                public DateTime Created { get; set; }
            }

            public class $$Order
            {
                public StringBuilder Notes { get; } = new();
            }

            """));
        Assert.Equal("Order.cs", Path.GetFileName(plan.NewPath));
        Assert.Equal(Lf("""
            using System.Text;

            namespace App;

            public class Order
            {
                public StringBuilder Notes { get; } = new();
            }

            """), plan.NewText);
        Assert.Equal(Lf("""
            using System;

            namespace App;

            public class Customer
            {
                public DateTime Created { get; set; }
            }

            """), plan.OldText);
    }

    [Fact]
    public async Task ABlockNamespaceIsKeptWithItsBracesAndIndentation()
    {
        var plan = await MoveAsync(Lf("""
            using System;
            using System.Collections.Generic;

            namespace App
            {
                public class $$Customer
                {
                    public DateTime Created { get; set; }
                }

                public class Order
                {
                    public List<int> Lines { get; } = new();
                }
            }

            """));
        Assert.Equal(Lf("""
            using System;

            namespace App
            {
                public class Customer
                {
                    public DateTime Created { get; set; }
                }
            }

            """), plan.NewText);
        Assert.Equal(Lf("""
            using System.Collections.Generic;

            namespace App
            {
                public class Order
                {
                    public List<int> Lines { get; } = new();
                }
            }

            """), plan.OldText);
    }

    [Fact]
    public async Task UsingsInsideTheNamespaceStayInsideIt()
    {
        var plan = await MoveAsync(Lf("""
            namespace App
            {
                using System;
                using System.Text;

                public class $$A
                {
                    public StringBuilder B { get; } = new();
                }

                public class C
                {
                    public DateTime D { get; set; }
                }
            }

            """));
        Assert.Equal(Lf("""
            namespace App
            {
                using System.Text;

                public class A
                {
                    public StringBuilder B { get; } = new();
                }
            }

            """), plan.NewText);
        Assert.Equal(Lf("""
            namespace App
            {
                using System;

                public class C
                {
                    public DateTime D { get; set; }
                }
            }

            """), plan.OldText);
    }

    [Fact]
    public async Task TypesInTheGlobalNamespaceMoveWithoutOne()
    {
        var plan = await MoveAsync("class A { }\n\nclass $$B { }\n");
        Assert.Equal("class B { }\n", plan.NewText);
        Assert.Equal("class A { }\n", plan.OldText);
    }

    [Fact]
    public async Task UsingStaticAndAliasesGoWhereTheyAreUsed()
    {
        var plan = await MoveAsync(Lf("""
            using static System.Math;
            using Text = System.Text.StringBuilder;
            using System;

            namespace App;

            public class Keep
            {
                public DateTime When { get; set; }
            }

            public class $$Move
            {
                public double Root(double value) => Sqrt(value);
                public Text Builder { get; } = new();
            }

            """));
        Assert.Contains("using static System.Math;", plan.NewText);
        Assert.Contains("using Text = System.Text.StringBuilder;", plan.NewText);
        Assert.DoesNotContain("using System;", plan.NewText);
        Assert.DoesNotContain("using static", plan.OldText);
        Assert.DoesNotContain("using Text", plan.OldText);
        Assert.Contains("using System;", plan.OldText);
    }

    [Fact]
    public async Task AUsingNothingNeededBeforeStaysInTheOldFile()
    {
        var plan = await MoveAsync(Lf("""
            using System;
            using System.IO;

            namespace App;

            public class Keep
            {
                public DateTime When { get; set; }
            }

            public class $$Move { }

            """));
        Assert.Contains("using System.IO;", plan.OldText);
        Assert.DoesNotContain("using", plan.NewText);
    }

    [Fact]
    public async Task AttributesDocumentationAndCommentsMoveWithTheType()
    {
        var plan = await MoveAsync(Lf("""
            using System;

            namespace App;

            public class Keep { }

            // Kept for the importer.
            /// <summary>An order.</summary>
            [Serializable]
            [Obsolete("Use Order2")]
            public class $$Order { }

            """));
        Assert.Equal(Lf("""
            using System;

            namespace App;

            // Kept for the importer.
            /// <summary>An order.</summary>
            [Serializable]
            [Obsolete("Use Order2")]
            public class Order { }

            """), plan.NewText);
        Assert.Equal("namespace App;\n\npublic class Keep { }\n", plan.OldText);
    }

    [Fact]
    public async Task TheFileHeaderIsCopiedAndKept()
    {
        var plan = await MoveAsync(Lf("""
            // Copyright (c) Contoso.
            // Licensed under MIT.

            namespace App;

            public class A { }

            public class $$B { }

            """));
        Assert.Equal("// Copyright (c) Contoso.\n// Licensed under MIT.\n\nnamespace App;\n\npublic class B { }\n", plan.NewText);
        Assert.StartsWith("// Copyright (c) Contoso.", plan.OldText);
    }

    [Fact]
    public async Task ACommentDirectlyAboveTheFirstTypeIsItsOwnNotAHeader()
    {
        var plan = await MoveAsync("// The first type.\npublic class $$A { }\n\npublic class B { }\n");
        Assert.Equal("// The first type.\npublic class A { }\n", plan.NewText);
        Assert.Equal("public class B { }\n", plan.OldText);
    }

    [Fact]
    public async Task AHeaderAboveTheFirstTypeStaysAHeaderWhenMovingIt()
    {
        var plan = await MoveAsync("// Header.\n\n/// <summary>A.</summary>\npublic class $$A { }\n\npublic class B { }\n");
        Assert.Equal("// Header.\n\n/// <summary>A.</summary>\npublic class A { }\n", plan.NewText);
        Assert.Equal("// Header.\n\npublic class B { }\n", plan.OldText);
    }

    [Fact]
    public async Task NullableAtTheTopOfTheFileIsCarried()
    {
        var plan = await MoveAsync("#nullable enable\nnamespace App;\n\npublic class A { }\n\npublic class $$B { public string? Name { get; set; } }\n");
        Assert.Equal("#nullable enable\n\nnamespace App;\n\npublic class B { public string? Name { get; set; } }\n", plan.NewText);
    }

    [Fact]
    public async Task NullableJustAboveTheTypeIsCarriedAndStaysInTheOldFile()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class A { }\n\n#nullable disable\npublic class $$B { }\n#nullable restore\n");
        Assert.Equal("#nullable disable\n\nnamespace App;\n\npublic class B { }\n", plan.NewText);
        Assert.DoesNotContain("class B", plan.OldText);
        Assert.Contains("#nullable disable", plan.OldText);
    }

    [Fact]
    public async Task ARestoredNullableContextIsNotWritten()
    {
        var plan = await MoveAsync("#nullable disable\npublic class A { }\n#nullable restore\n\npublic class $$B { }\n");
        Assert.Equal("public class B { }\n", plan.NewText);
    }

    [Fact]
    public async Task DisabledWarningsAreCarried()
    {
        var plan = await MoveAsync("#pragma warning disable CS0168, CS0219\n#pragma warning restore CS0219\nnamespace App;\n\npublic class A { }\n\npublic class $$B { }\n");
        Assert.Equal("#pragma warning disable CS0168\n\nnamespace App;\n\npublic class B { }\n", plan.NewText);
    }

    [Fact]
    public async Task DefinesAreCarried()
    {
        var plan = await MoveAsync("#define TRACE_ORDERS\nnamespace App;\n\npublic class A { }\n\n#if TRACE_ORDERS\npublic class $$B { }\n#endif\n");
        Assert.Equal("#define TRACE_ORDERS\n\nnamespace App;\n\n#if TRACE_ORDERS\npublic class B { }\n#endif\n", plan.NewText);
    }

    [Fact]
    public async Task AnIfAroundOnlyTheTypeMovesWithIt()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class A { }\n\n#if DEBUG\npublic class $$B { }\n#endif\n");
        Assert.Equal("namespace App;\n\n#if DEBUG\npublic class B { }\n#endif\n", plan.NewText);
        Assert.Equal("namespace App;\n\npublic class A { }\n", plan.OldText);
    }

    [Fact]
    public async Task AnIfAroundSeveralTypesIsRepeatedAndKept()
    {
        var plan = await MoveAsync("namespace App;\n\n#if DEBUG\npublic class A { }\n\npublic class $$B { }\n#endif\n");
        Assert.Equal("namespace App;\n\n#if DEBUG\npublic class B { }\n#endif\n", plan.NewText);
        Assert.Equal("namespace App;\n\n#if DEBUG\npublic class A { }\n#endif\n", plan.OldText);
    }

    [Fact]
    public async Task AnElseBranchBecomesTheNegatedCondition()
    {
        // A sits in inactive text, so Keep is there to make B one of two types rather than the only one.
        var plan = await MoveAsync("namespace App;\n\npublic class Keep { }\n\n#if RELEASE\npublic class A { }\n#else\npublic class $$B { }\n#endif\n");
        Assert.Equal("namespace App;\n\n#if !RELEASE\npublic class B { }\n#endif\n", plan.NewText);
        Assert.Contains("#else", plan.OldText);
    }

    [Fact]
    public async Task AnElifBranchExcludesTheBranchesBeforeIt()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class Keep { }\n\n#if RELEASE\npublic class A { }\n#elif DEBUG && !TRACE\npublic class $$B { }\n#endif\n");
        Assert.Equal("namespace App;\n\n#if !RELEASE && (DEBUG && !TRACE)\npublic class B { }\n#endif\n", plan.NewText);
    }

    [Fact]
    public async Task ARegionAroundOnlyTheTypeMovesWithIt()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class A { }\n\n#region Helpers\npublic class $$B { }\n#endregion\n");
        Assert.Equal("namespace App;\n\n#region Helpers\npublic class B { }\n#endregion\n", plan.NewText);
        Assert.Equal("namespace App;\n\npublic class A { }\n", plan.OldText);
    }

    [Fact]
    public async Task ARegionAroundSeveralTypesStays()
    {
        var plan = await MoveAsync("namespace App;\n\n#region Types\npublic class A { }\n\npublic class $$B { }\n#endregion\n");
        Assert.Equal("namespace App;\n\npublic class B { }\n", plan.NewText);
        Assert.Equal("namespace App;\n\n#region Types\npublic class A { }\n#endregion\n", plan.OldText);
    }

    [Fact]
    public async Task ARegionInsideAnIfBothAroundOnlyTheTypeMoveTogether()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class A { }\n\n#if DEBUG\n#region Debug\npublic class $$B { }\n#endregion\n#endif\n");
        Assert.Equal("namespace App;\n\n#if DEBUG\n#region Debug\npublic class B { }\n#endregion\n#endif\n", plan.NewText);
        Assert.Equal("namespace App;\n\npublic class A { }\n", plan.OldText);
    }

    [Fact]
    public async Task APartialTypeMovesOnlyThePartAtTheCaret()
    {
        var plan = await MoveAsync("namespace App;\n\npublic partial class Item { }\n\npublic partial class $$Order { public int A; }\n\npublic partial class Order { public int B; }\n");
        Assert.Equal("Order.cs", Path.GetFileName(plan.NewPath));
        Assert.Equal("namespace App;\n\npublic partial class Order { public int A; }\n", plan.NewText);
        Assert.Contains("public partial class Order { public int B; }", plan.OldText);
        Assert.DoesNotContain("public int A;", plan.OldText);
    }

    [Theory]
    [InlineData("public record $$Point(int X, int Y);", "Point.cs", "public record Point(int X, int Y);")]
    [InlineData("public readonly record struct $$Size(int W, int H);", "Size.cs", "public readonly record struct Size(int W, int H);")]
    [InlineData("public enum $$Color { Red, Green }", "Color.cs", "public enum Color { Red, Green }")]
    [InlineData("public delegate void $$Changed(object sender);", "Changed.cs", "public delegate void Changed(object sender);")]
    [InlineData("public interface $$IShape { double Area { get; } }", "IShape.cs", "public interface IShape { double Area { get; } }")]
    [InlineData("public struct $$Money { public decimal Amount; }", "Money.cs", "public struct Money { public decimal Amount; }")]
    [InlineData("internal static class $$Extensions { public static int Twice(this int value) => value * 2; }", "Extensions.cs", "internal static class Extensions { public static int Twice(this int value) => value * 2; }")]
    public async Task EveryKindOfTypeMoves(string declaration, string file, string expected)
    {
        var plan = await MoveAsync("namespace App;\n\npublic class Keep { }\n\n" + declaration + "\n");
        Assert.Equal(file, Path.GetFileName(plan.NewPath));
        Assert.Equal("namespace App;\n\n" + expected + "\n", plan.NewText);
        Assert.Equal("namespace App;\n\npublic class Keep { }\n", plan.OldText);
    }

    [Fact]
    public async Task AGenericTypeGoesToItsPlainName()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class Keep { }\n\npublic class $$Result<T> { public T? Value; }\n");
        Assert.Equal("Result.cs", Path.GetFileName(plan.NewPath));
    }

    [Fact]
    public async Task AGenericTypeBesideItsNonGenericNamesakeGetsBraces()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class Result { }\n\npublic class $$Result<T> { public T? Value; }\n");
        Assert.Equal("Result{T}.cs", Path.GetFileName(plan.NewPath));
    }

    [Fact]
    public async Task AGenericTypeWhosePlainNameIsTakenGetsBraces()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class Keep { }\n\npublic class $$Pair<TKey, TValue> { }\n", existing: new Dictionary<string, string> { ["Pair.cs"] = "class Pair { }" });
        Assert.Equal("Pair{TKey,TValue}.cs", Path.GetFileName(plan.NewPath));
    }

    [Fact]
    public async Task WindowsLineEndingsAreKept()
    {
        var plan = await MoveAsync("using System;\r\n\r\nnamespace App\r\n{\r\n    public class A { }\r\n\r\n    public class $$B\r\n    {\r\n        public DateTime When;\r\n    }\r\n}\r\n");
        Assert.Equal("using System;\r\n\r\nnamespace App\r\n{\r\n    public class B\r\n    {\r\n        public DateTime When;\r\n    }\r\n}\r\n", plan.NewText);
        Assert.Equal("namespace App\r\n{\r\n    public class A { }\r\n}\r\n", plan.OldText);
    }

    [Fact]
    public async Task TabsAreKept()
    {
        var plan = await MoveAsync("namespace App\n{\n\tpublic class A { }\n\n\tpublic class $$B\n\t{\n\t\tpublic int Count;\n\t}\n}\n");
        Assert.Equal("namespace App\n{\n\tpublic class B\n\t{\n\t\tpublic int Count;\n\t}\n}\n", plan.NewText);
        Assert.Equal("namespace App\n{\n\tpublic class A { }\n}\n", plan.OldText);
    }

    [Fact]
    public async Task AByteOrderMarkInTheTextIsKept()
    {
        var plan = await MoveAsync("\uFEFFnamespace App;\n\npublic class A { }\n\npublic class $$B { }\n");
        Assert.Equal("\uFEFFnamespace App;\n\npublic class B { }\n", plan.NewText);
        Assert.StartsWith("\uFEFF", plan.OldText);
    }

    [Fact]
    public async Task TheOnlyTypeOfAFileRenamesTheFileInstead()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class $$Customer { }\n", "Class1.cs");
        Assert.True(plan.IsRename);
        Assert.Equal("Customer.cs", Path.GetFileName(plan.NewPath));
        Assert.Null(plan.NewText);
    }

    [Fact]
    public async Task AnEmptyFileOfTheNameIsFilled()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class A { }\n\npublic class $$B { }\n", existing: new Dictionary<string, string> { ["B.cs"] = "  \n" });
        Assert.True(plan.ReplacesEmptyFile);
        Assert.Equal("namespace App;\n\npublic class B { }\n", plan.NewText);
    }

    [Fact]
    public async Task BothFilesCompileAfterTheMove()
    {
        var source = Lf("""
            using System;
            using System.Linq;

            namespace App;

            public class Customer
            {
                public Order[] Orders { get; } = [];
                // Not Count(): System.MemoryExtensions also has a Count, so the compiler would still call using System used.
                public Order? First => Orders.FirstOrDefault(order => order.Total > 0);
            }

            /// <summary>Belongs to a <see cref="Customer"/>.</summary>
            public class $$Order
            {
                public decimal Total { get; set; }
                public DateTime Placed { get; set; }
            }

            """);
        var position = source.IndexOf("$$", StringComparison.Ordinal);
        source = source.Replace("$$", "", StringComparison.Ordinal);
        using var fixture = new TypeFileFixture();
        var project = fixture.Project("App");
        var document = fixture.File(project, "Customer.cs", source);
        var plan = await TypeFileMover.PlanAsync(document, position, _ => null);
        var errors = await TypeFileFixture.ErrorsAsync(fixture.With(new Dictionary<string, string> { [plan.OldPath] = plan.OldText!, [plan.NewPath] = plan.NewText! }));
        Assert.Empty(errors);
        Assert.Contains("using System.Linq;", plan.OldText);
        Assert.DoesNotContain("using System;", plan.OldText);
        Assert.Contains("using System;", plan.NewText);
        Assert.DoesNotContain("System.Linq", plan.NewText);
    }

    [Fact]
    public async Task AUsingNeededOnlyByACrefMovesWithTheType()
    {
        var plan = await MoveAsync(Lf("""
            using System.Text;

            namespace App;

            public class Keep { }

            /// <summary>Like a <see cref="StringBuilder"/>.</summary>
            public class $$Buffer { }

            """));
        Assert.Contains("using System.Text;", plan.NewText);
        Assert.DoesNotContain("using System.Text;", plan.OldText);
    }

    [Fact]
    public async Task NestedNamespacesAreRepeated()
    {
        var plan = await MoveAsync("namespace App\n{\n    namespace Models\n    {\n        public class A { }\n\n        public class $$B { }\n    }\n}\n");
        Assert.Equal("namespace App\n{\n    namespace Models\n    {\n        public class B { }\n    }\n}\n", plan.NewText);
        Assert.Equal("namespace App\n{\n    namespace Models\n    {\n        public class A { }\n    }\n}\n", plan.OldText);
    }

    [Theory]
    [InlineData("namespace App;\n\npublic class Outer\n{\n    public class $$Inner { }\n}\n\npublic class Other { }\n", "nested inside Outer")]
    [InlineData("namespace $$App;\n\npublic class A { }\npublic class B { }\n", "Put the caret")]
    [InlineData("namespace App;\n\npublic class $$Source { }\n", "declares only Source")]
    [InlineData("namespace App;\n\npublic class $$Source { }\n\npublic class Other { }\n", "already in Source.cs")]
    [InlineData("namespace App;\n\npublic class $$Broken {\n\npublic class Other { }\n", "syntax errors")]
    [InlineData("namespace App;\n\npublic class A { } public class $$B { }\n", "shares a line")]
    public async Task TheMoveIsRefusedWithItsReason(string source, string reason) =>
        Assert.Contains(reason, await RefusedAsync(source));

    [Fact]
    public async Task ATargetThatExistsWithContentRefusesTheMove() =>
        Assert.Contains("B.cs already exists", await RefusedAsync("namespace App;\n\npublic class A { }\n\npublic class $$B { }\n", existing: new Dictionary<string, string> { ["B.cs"] = "class B { }" }));

    [Fact]
    public async Task TheCodeBehindClassStaysWithItsView() =>
        Assert.Contains("code-behind", await RefusedAsync("namespace App;\n\npublic partial class $$MainWindow { }\n\ninternal class Helper { }\n", "MainWindow.xaml.cs"));

    [Fact]
    public async Task AHelperMovesOutOfACodeBehind()
    {
        var plan = await MoveAsync("namespace App;\n\npublic partial class MainWindow { }\n\ninternal class $$Helper { }\n", "MainWindow.xaml.cs");
        Assert.Equal("Helper.cs", Path.GetFileName(plan.NewPath));
    }

    [Fact]
    public async Task GeneratedFilesAreNotChanged() =>
        Assert.Contains("generated", await RefusedAsync("namespace App;\n\npublic class A { }\n\npublic class $$B { }\n", "Source.g.cs"));

    [Fact]
    public async Task UsingsOfAnEarlierNamespaceDoNotShiftWhichUsingsTheNewFileKeeps()
    {
        var plan = await MoveAsync(Lf("""
            namespace First
            {
                using System.Linq;

                public static class Query { public static int Count(int[] values) => values.Count(); }
            }

            namespace App
            {
                using System.Text;
                using System.Collections;

                public class Keep { public IEnumerable? Items; }

                public class $$Buffer { public StringBuilder Text { get; } = new(); }
            }

            """));
        Assert.Equal(Lf("""
            namespace App
            {
                using System.Text;

                public class Buffer { public StringBuilder Text { get; } = new(); }
            }

            """), plan.NewText);
        Assert.Contains("using System.Collections;", plan.OldText);
        Assert.Contains("using System.Linq;", plan.OldText);
    }

    [Fact]
    public async Task ATypeThatUsesAFileTypeThatStaysIsRefused() =>
        Assert.Equal("Customer uses Cache, which is declared with the file modifier and can only be used in this file. Move them together by hand, or remove file from Cache first.",
            await RefusedAsync("namespace App;\n\npublic class $$Customer { public void M() { _ = new Cache(); } }\n\nfile class Cache { }\n"));

    [Fact]
    public async Task AFileTypeThatOthersInTheFileUseIsRefused() =>
        Assert.Equal("Cache is declared with the file modifier, and Customer in this file uses it. Move them together by hand, or remove file from Cache first.",
            await RefusedAsync("namespace App;\n\npublic class Customer { public void M() { _ = new Cache(); } }\n\nfile class $$Cache { }\n"));

    [Fact]
    public async Task AFileTypeNothingElseUsesMoves()
    {
        var plan = await MoveAsync("namespace App;\n\npublic class Customer { }\n\nfile class $$Cache { public Cache Self => this; }\n");
        Assert.Equal("namespace App;\n\nfile class Cache { public Cache Self => this; }\n", plan.NewText);
    }

    // Every part the new file is built from (header, #nullable and #define state, usings, a block namespace, a repeated #if, the
    // closing brace) and the blank lines tidied in the old file, once with each line ending.
    private const string EveryPart = "// Header.\n\n#define TRACE\n#nullable enable\nusing System;\nusing System.Text;\n\nnamespace App\n{\n#if DEBUG\n    public class A { public DateTime When; }\n\n    /// <summary>B.</summary>\n    public class $$B { public StringBuilder Text = new(); }\n#endif\n\n    public class C { }\n}\n";

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task BothFilesKeepTheLineEndingOfTheSource(string eol)
    {
        var plan = await MoveAsync(EveryPart.Replace("\n", eol, StringComparison.Ordinal));
        AssertEndings(eol, plan.NewText);
        AssertEndings(eol, plan.OldText);
        Assert.Equal("// Header.\n\n#define TRACE\n#nullable enable\n\nusing System.Text;\n\nnamespace App\n{\n#if DEBUG\n    /// <summary>B.</summary>\n    public class B { public StringBuilder Text = new(); }\n#endif\n}\n"
            .Replace("\n", eol, StringComparison.Ordinal), plan.NewText);
    }
}
