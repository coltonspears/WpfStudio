using WpfStudio.Core.Text;

namespace WpfStudio.Workspace.Tests;

/// <summary>What the list after a dot offers to make of the expression before it.</summary>
public sealed class PostfixExpressionTests
{
    private static string Method(string body, string signature = "void Run(IReadOnlyList<Order> orders, Order order, string name, bool ready, int count)") => $$"""
        using System;
        using System.Collections.Generic;
        using System.IO;
        using System.Threading.Tasks;
        enum State { Open, Closed }
        class Order { public string? Note; public State State; public List<string> Lines = []; public bool IsPaid() => true; public static Task<Order> LoadAsync() => null!; }
        class Fixture
        {
            static List<Order> GetOrders() => [];
            {{signature}}
            {
                {{body}}
            }
        }
        """;

    /// <summary>The text after accepting each template offered at <c>$$</c>, with | where the caret ends up. Empty when none is offered.</summary>
    private static async Task<Dictionary<string, string>> OfferedAsync(string source)
    {
        using var fixture = RoslynFixture.Create(source.ReplaceLineEndings("\n"));
        var found = await PostfixExpressions.LookUpAsync(fixture.Document, fixture.Position, fixture.Position, CancellationToken.None);
        if (found is null) return [];
        var text = (await fixture.Document.GetTextAsync()).ToString();
        int line = text.LastIndexOf('\n', found.Start) + 1;
        // Everything up to the caret is replaced; only the rest of that line matters to a test.
        var before = text[line..found.Start].TrimStart();
        int end = text.IndexOf('\n', fixture.Position);
        return found.Items.ToDictionary(item => item.Name, item => before + Expand(item.Body) + text[fixture.Position..end]);
    }

    private static string Expand(string body)
    {
        var fields = new Dictionary<string, string>();
        return string.Concat(SnippetCatalog.Parse(body).Select(part => part switch
        {
            SnippetLiteral literal => literal.Text,
            SnippetField field => fields[field.Name] = field.Default,
            SnippetMirror mirror => fields[mirror.Name],
            SnippetCaret => "|",
            _ => ""
        }));
    }

    [Fact]
    public async Task ACollectionIsLoopedOverWithANameForItsElements()
    {
        var offered = await OfferedAsync(Method("orders.$$"));
        Assert.Equal("foreach (var order2 in orders)\n{\n    |\n}", offered["foreach"]); // "order" is a parameter already.
        Assert.Equal("for (int i = 0; i < orders.Count; i++)\n{\n    |\n}", offered["for"]);
        Assert.Equal("for (int i = orders.Count - 1; i >= 0; i--)\n{\n    |\n}", offered["forr"]);
        Assert.False(offered.ContainsKey("if"));
        Assert.Equal("foreach (var line in order.Lines)\n{\n    |\n}", (await OfferedAsync(Method("order.Lines.$$")))["foreach"]);
        Assert.Equal("foreach (var character in name)\n{\n    |\n}", (await OfferedAsync(Method("name.$$")))["foreach"]);
        Assert.Equal("foreach (var order2 in GetOrders())\n{\n    |\n}", (await OfferedAsync(Method("GetOrders().$$")))["foreach"]);
    }

    [Fact]
    public async Task AConditionBecomesABranchOrIsNegated()
    {
        var offered = await OfferedAsync(Method("ready.$$"));
        Assert.Equal("if (ready)\n{\n    |\n}", offered["if"]);
        Assert.Equal("if (!ready)\n{\n    |\n}", offered["else"]);
        Assert.Equal("while (ready)\n{\n    |\n}", offered["while"]);
        Assert.False(offered.ContainsKey("not")); // It would be a statement that does nothing.

        var inside = await OfferedAsync(Method("if (count > 0 && order.IsPaid().$$) return;"));
        Assert.Equal("if (count > 0 && !order.IsPaid()|) return;", inside["not"]);
        Assert.False(inside.ContainsKey("if"));
    }

    [Fact]
    public async Task NullChecksAreForWhatCanBeNull()
    {
        var offered = await OfferedAsync(Method("order.Note.$$"));
        Assert.Equal("if (order.Note is null)\n{\n    |\n}", offered["null"]);
        Assert.Equal("if (order.Note is not null)\n{\n    |\n}", offered["notnull"]);
        Assert.False((await OfferedAsync(Method("count.$$"))).ContainsKey("null"));
    }

    [Fact]
    public async Task AValueIsKeptReturnedOrThrown()
    {
        Assert.Equal("var orders2 = GetOrders();|", (await OfferedAsync(Method("GetOrders().$$")))["var"]);
        Assert.False((await OfferedAsync(Method("count.$$"))).ContainsKey("var")); // It is one already.
        Assert.Equal("return count;|", (await OfferedAsync(Method("count.$$", "int Run(int count)")))["return"]);
        Assert.False((await OfferedAsync(Method("count.$$", "Order Run(int count)"))).ContainsKey("return"));
        Assert.Equal("throw new InvalidOperationException();|", (await OfferedAsync(Method("new InvalidOperationException().$$")))["throw"]);
        Assert.Equal("using var fileStream = File.OpenRead(name);|", (await OfferedAsync(Method("File.OpenRead(name).$$")))["using"]);
        // A semicolon that is there already is used, and then no block can follow.
        var closed = await OfferedAsync(Method("GetOrders().$$;"));
        Assert.Equal("var orders2 = GetOrders()|;", closed["var"]);
        Assert.False(closed.ContainsKey("foreach"));
    }

    [Fact]
    public async Task ATaskIsAwaitedOnlyWhereThatIsPossible()
    {
        var offered = await OfferedAsync(Method("Order.LoadAsync().$$", "async Task Run()"));
        Assert.Equal("await Order.LoadAsync();|", offered["await"]);
        Assert.False(offered.ContainsKey("using"));
        Assert.Equal("var order = await Order.LoadAsync()|;", (await OfferedAsync(Method("var order = Order.LoadAsync().$$;", "async Task Run()")))["await"]);
        Assert.False((await OfferedAsync(Method("Order.LoadAsync().$$"))).ContainsKey("await"));
    }

    [Fact]
    public async Task ATypeIsConstructedAndAValueCast()
    {
        Assert.Equal("var copy = new Order(|);", (await OfferedAsync(Method("var copy = Order.$$;")))["new"]);
        Assert.Equal("var copy = typeof(Order)|;", (await OfferedAsync(Method("var copy = Order.$$;")))["typeof"]);
        Assert.Equal("var half = ((double)count)|;", (await OfferedAsync(Method("var half = count.$$;")))["cast"]);
        Assert.Equal("var text = nameof(order.State)|;", (await OfferedAsync(Method("var text = order.State.$$;")))["nameof"]);
        Assert.Equal("switch (order.State)\n{\n    |\n}", (await OfferedAsync(Method("order.State.$$")))["switch"]);
    }

    [Fact]
    public async Task NothingIsOfferedWhereTheExpressionCannotMove()
    {
        Assert.Empty(await OfferedAsync(Method("order?.Lines.$$")));
        Assert.Empty(await OfferedAsync("using System.$$;\nclass C { }\n"));
        Assert.Empty(await OfferedAsync(Method("System.$$")));
        Assert.Empty(await OfferedAsync(Method("missing.$$")));
    }

    [Fact]
    public async Task ADollarInTheExpressionIsKeptAsText()
    {
        var offered = await OfferedAsync(Method("$\"{count}\".Trim().$$"));
        Assert.Equal("if ($\"{count}\".Trim() is null)\n{\n    |\n}", offered["null"]);
    }
}
