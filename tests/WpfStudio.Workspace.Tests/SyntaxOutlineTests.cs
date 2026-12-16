using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Core.Text;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>The steps a selection takes through code and markup, and what a file's structure lists.</summary>
public sealed class SyntaxOutlineTests
{
    private static List<string> Steps(string marked, bool xaml = false)
    {
        marked = marked.ReplaceLineEndings("\n");
        int start = marked.IndexOf('|'), length = 0;
        var text = marked.Remove(start, 1);
        var steps = new List<string>();
        while (true)
        {
            var syntax = xaml ? XamlOutline.Around(text, start, length).Select(range => new TextRange(range.Start, range.Length))
                : SyntaxOutline.Around(CSharpSyntaxTree.ParseText(text).GetRoot(), new(start, length)).Select(span => new TextRange(span.Start, span.Length));
            if (SelectionRanges.Next(text, start, length, syntax) is not { } next) break;
            steps.Add(text.Substring(next.Start, next.Length));
            (start, length) = (next.Start, next.Length);
        }
        Assert.Equal(text, steps[^1]);
        return steps;
    }

    [Fact]
    public void CodeGrowsFromANameToItsMemberAndType()
    {
        var steps = Steps("""
            class Cart
            {
                /// <summary>Adds up.</summary>
                int Total(int rate)
                {
                    Log("start");
                    return Sum(lines, ra|te) + 1;
                }
            }
            """);
        Assert.Equal(["rate", "lines, rate", "(lines, rate)", "Sum(lines, rate)", "Sum(lines, rate) + 1", "return Sum(lines, rate) + 1;"], steps.Take(6));
        Assert.StartsWith("Log(\"start\");", steps[6]);
        Assert.StartsWith("{\n        Log", steps[7]);
        Assert.StartsWith("int Total", steps[8]);
        Assert.StartsWith("/// <summary>", steps[9]);
        Assert.Equal(11, steps.Count);
    }

    [Fact]
    public void AStringIsSelectedWithoutItsQuotesFirst() =>
        Assert.Equal(["world", "hello world", "\"hello world\"", "(\"hello world\")", "Log(\"hello world\")", "Log(\"hello world\");"], Steps("Log(\"hello wor|ld\");"));

    [Fact]
    public void ACommentGrowsToTheCommentsItIsReadWith()
    {
        var steps = Steps("class C\n{\n    // One line\n    // and an|other.\n    int x;\n}");
        Assert.Equal(["another", "// and another.", "// One line\n    // and another."], steps.Take(3));
    }

    [Fact]
    public void TheCaretAfterANameStandsForThatName() => Assert.Equal("total", Steps("class C { int total|; }")[0]);

    [Fact]
    public void MarkupGrowsFromAnArgumentToItsElement()
    {
        var steps = Steps("""<Grid><TextBlock Text="{Binding Name, Converter={StaticResource Up|per}}" Margin="4" /><Border /></Grid>""", xaml: true);
        Assert.Equal(["Upper", "StaticResource Upper", "{StaticResource Upper}", "Converter={StaticResource Upper}", "Binding Name, Converter={StaticResource Upper}",
            "{Binding Name, Converter={StaticResource Upper}}", "Text=\"{Binding Name, Converter={StaticResource Upper}}\""], steps.Take(7));
        Assert.StartsWith("<TextBlock", steps[7]);
        Assert.EndsWith("/>", steps[7]);
        Assert.StartsWith("<TextBlock", steps[8]);
        Assert.EndsWith("<Border />", steps[8]);
        Assert.Equal(10, steps.Count);
    }

    [Fact]
    public void MarkupCommentsAndClosingTagsAreSteps()
    {
        Assert.Equal(["words", "some words", "<!-- some words -->"], Steps("<Grid>\n  <!-- some wor|ds -->\n</Grid>", xaml: true).Take(3));
        Assert.Equal(["Columns", "Grid.Columns", "</Grid.Columns>", "<Grid.Columns></Grid.Columns>"], Steps("<Grid><Grid.Columns></Grid.Col|umns></Grid>", xaml: true).Take(4));
    }

    [Fact]
    public void StructureListsTypesAndMembersWithWhatTheyTakeAndGive()
    {
        var entries = SyntaxOutline.Declarations(CSharpSyntaxTree.ParseText("""
            namespace Shop;
            public record Line(int Count);
            class Cart<T> : Base
            {
                private const int Limit = 3;
                private int _a, _b;
                public event EventHandler? Changed;
                public Cart(string name) { }
                public T? Last { get; set; }
                public string this[int index] => "";
                public async Task<int> SumAsync<TKey>(IReadOnlyList<Line> lines,
                    TKey key) { int Local() => 0; return 0; }
                public static bool operator ==(Cart<T> a, Cart<T> b) => true;
                enum State { Open }
            }
            delegate void Handler(object sender);
            """).GetRoot(), CancellationToken.None);

        Assert.Equal(
            [("Line", "Record", null, null), ("Cart<T>", "Class", null, null), ("Limit", "Constant", "int", "Cart"), ("_a", "Field", "int", "Cart"), ("_b", "Field", "int", "Cart"),
             ("Changed", "Event", "EventHandler?", "Cart"), ("Cart(string name)", "Constructor", null, "Cart"), ("Last", "Property", "T?", "Cart"), ("this[int index]", "Property", "string", "Cart"),
             ("SumAsync<TKey>(IReadOnlyList<Line> lines, TKey key)", "Method", "Task<int>", "Cart"), ("operator ==(Cart<T> a, Cart<T> b)", "Method", "bool", "Cart"),
             ("State", "Enum", null, "Cart"), ("Open", "Enum member", null, "Cart.State"), ("Handler(object sender)", "Delegate", "void", null)],
            entries.Select(entry => (entry.Name, entry.Kind, entry.Type, entry.Container)));
        Assert.Equal((2, 15), (entries[0].Line, entries[0].Column));
        Assert.Equal((11, 28), (entries[9].Line, entries[9].Column));
    }

    [Fact]
    public void MarkupStructureListsNamesKeysAndTypesStyled()
    {
        var entries = XamlOutline.Declarations("""
            <Window x:Class="Shop.MainWindow" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Window.Resources>
                <SolidColorBrush x:Key="Accent" Color="Red" />
                <Style TargetType="{x:Type Button}" />
                <DataTemplate DataType="{x:Type vm:Order}"><TextBlock x:Name="Label" /></DataTemplate>
              </Window.Resources>
              <Grid>
                <Button Content="Go"
                        Name="GoButton" />
              </Grid>
            </Window>
            """.ReplaceLineEndings("\n"));
        Assert.Equal([("MainWindow", "Window", null), ("Accent", "SolidColorBrush", "MainWindow"), ("Button", "Style", "MainWindow"), ("vm:Order", "DataTemplate", "MainWindow"),
            ("Label", "TextBlock", "vm:Order"), ("GoButton", "Button", "MainWindow")], entries.Select(entry => (entry.Name, entry.Kind, entry.Container)));
        Assert.Equal([(1, 18), (3, 29), (4, 24), (5, 29), (5, 67), (9, 19)], entries.Select(entry => (entry.Line, entry.Column)));
    }
}
