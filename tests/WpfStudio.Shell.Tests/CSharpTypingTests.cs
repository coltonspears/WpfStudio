using WpfStudio.App.Services;

namespace WpfStudio.Shell.Tests;

public sealed class CSharpTypingTests
{
    /// <summary>Applies the plan for <paramref name="input"/> typed at the | in <paramref name="marked"/>; null when the editor's default applies.</summary>
    private static string? Type(string marked, string input, bool pairs = true)
    {
        var caret = marked.IndexOf('|');
        var text = marked.Remove(caret, 1);
        var plan = CSharpTypingService.GetEdit(text, caret, 0, input, "    ", "\n", pairs);
        if (plan is null) return null;
        var result = text.Remove(plan.Edit.Start, plan.Edit.Length).Insert(plan.Edit.Start, plan.Edit.NewText);
        return result.Insert(plan.CaretOffset, "|");
    }

    private static string? Backspace(string marked)
    {
        var caret = marked.IndexOf('|');
        var text = marked.Remove(caret, 1);
        var plan = CSharpTypingService.Backspace(text, caret);
        return plan is null ? null : text.Remove(plan.Edit.Start, plan.Edit.Length).Insert(plan.Edit.Start, plan.Edit.NewText).Insert(plan.CaretOffset, "|");
    }

    [Theory]
    [InlineData("    Run(x|)", "    Run(x);|")]
    [InlineData("    var y = Run(Read(x|))", "    var y = Run(Read(x));|")]
    [InlineData("    return items[Find(x|)]", "    return items[Find(x)];|")]
    [InlineData("    Run(\"a)\"|) ", "    Run(\"a)\");| ")]
    [InlineData("    Run( x | )", "    Run( x  );|")]
    [InlineData("    Run(x|);", "    Run(x);|")]
    [InlineData("    if (ready) Run(x|)", "    if (ready) Run(x);|")]
    [InlineData("    else if (Is(\")\", ')')) Run(x|)", "    else if (Is(\")\", ')')) Run(x);|")]
    [InlineData("    each(x => { Run(x|)\n    })", "    each(x => { Run(x);|\n    })")]
    public void ASemicolonInsideACallGoesToItsEnd(string typedAt, string expected) => Assert.Equal(expected, Type(typedAt, ";"));

    [Theory]
    [InlineData("    for (var i = 0|)")]
    [InlineData("    for (var i = 0; i < Count(x|))")]
    [InlineData("    if (Is(x|))")]
    [InlineData("    Run(x|, y)")]
    [InlineData("    Run(Read(x|)")]
    [InlineData("    Run(x|) + 1")]
    [InlineData("    Run(\"x|\")")]
    [InlineData("    Run(x)|")]
    [InlineData("    // Run(x|)")]
    [InlineData("    items.Add(new() { Name = x| })")]
    public void AnyOtherSemicolonStaysWhereItIsTyped(string typedAt) => Assert.Null(Type(typedAt, ";"));

    [Fact]
    public void EnterBetweenBracesOpensAnIndentedLineAndMovesTheClosingBraceDown()
    {
        Assert.Equal("    void Run()\n    {\n        |\n    }", Type("    void Run()\n    {|}", "\n"));
        Assert.Equal("    void Run() {\n        |\n    }", Type("    void Run() {| }", "\n"));
    }

    [Fact]
    public void EnterAfterAnOpeningBraceIndentsTheRestOfTheLine()
        => Assert.Equal("{\n    |Run();", Type("{| Run();", "\n"));

    [Fact]
    public void EnterBeforeAClosingBraceLinesItUpWithItsBlock()
        => Assert.Equal("class C\n{\n    void M() { Run();\n    |}\n}", Type("class C\n{\n    void M() { Run();|}\n}", "\n"));

    [Fact]
    public void EnterAfterABracelessHeaderIndentsTheBody()
    {
        Assert.Equal("    if (ready)\n        |", Type("    if (ready)|", "\n"));
        Assert.Equal("    else\n        |", Type("    else|", "\n"));
        Assert.Null(Type("    if (a) Run(b);|", "\n"));
        Assert.Null(Type("    Run(b)|", "\n"));
    }

    [Fact]
    public void BraceTypedOnTheBodyLineOfAHeaderSnapsBackToTheHeader()
    {
        Assert.Equal("    if (ready)\n    {|}", Type("    if (ready)\n        |", "{"));
        Assert.Equal("    if (ready)\n    {|", Type("    if (ready)\n        |", "{", pairs: false));
    }

    [Fact]
    public void OpeningBracketsAndQuotesBringTheirClosingOnes()
    {
        Assert.Equal("Run(|)", Type("Run|", "("));
        Assert.Equal("items[|]", Type("items|", "["));
        Assert.Equal("var o = new Order {|}", Type("var o = new Order |", "{"));
        Assert.Equal("var s = \"|\";", Type("var s = |;", "\""));
        Assert.Equal("var s = $\"|\"", Type("var s = $|", "\""));
        Assert.Equal("var c = '|'", Type("var c = |", "'"));
        Assert.Equal("Run(Read(|))", Type("Run(Read|)", "("));
        // Before a name the bracket opens what is already there, and after a name a quote is not the start of a literal.
        Assert.Null(Type("Run|value", "("));
        Assert.Null(Type("var s = name|", "\""));
        Assert.Null(Type("Run|", "(", pairs: false));
        Assert.Null(Type("var s = |;", "\"", pairs: false));
    }

    [Fact]
    public void TypingAClosingBracketOrQuoteThatIsAlreadyThereMovesPastIt()
    {
        Assert.Equal("Run()|", Type("Run(|)", ")"));
        Assert.Equal("items[0]|", Type("items[0|]", "]"));
        Assert.Equal("var s = \"text\"|;", Type("var s = \"text|\";", "\""));
        Assert.Equal("var c = 'x'|;", Type("var c = 'x|';", "'"));
        Assert.Equal("new Order { }|", Type("new Order { |}", "}"));
        // One closer short: the typed one is the missing one.
        Assert.Null(Type("Run(Read(x|)", ")"));
        // An escaped quote inside a string is typed, except in a verbatim string, where a backslash escapes nothing.
        Assert.Null(Type("var s = \"a\\|\";", "\""));
        Assert.Equal("var s = @\"C:\\\"|;", Type("var s = @\"C:\\|\";", "\""));
    }

    [Fact]
    public void QuotesInCommentsAndTheThirdQuoteOfARawStringAreJustTyped()
    {
        Assert.Null(Type("// don|", "'"));
        Assert.Null(Type("/* say | */", "\""));
        Assert.Equal("var s = \"\"|", Type("var s = \"|\"", "\""));
        Assert.Null(Type("var s = \"\"|", "\""));
    }

    [Fact]
    public void BackspaceBetweenAnEmptyPairRemovesBoth()
    {
        Assert.Equal("Run|;", Backspace("Run(|);"));
        Assert.Equal("var s = |;", Backspace("var s = \"|\";"));
        Assert.Equal("var o = new Order |", Backspace("var o = new Order {|}"));
        // Two literals side by side are not a pair, and neither is a bracket inside a string.
        Assert.Null(Backspace("var s = \"a\"|\"b\";"));
        Assert.Null(Backspace("var s = \"(|)\";"));
        Assert.Null(Backspace("Run(a|)"));
    }

    [Fact]
    public void AnOpenerTypedOverASelectionWrapsIt()
    {
        const string text = "var total = price + tax;";
        int start = text.IndexOf("price", StringComparison.Ordinal);
        var plan = CSharpTypingService.Surround(text, start, "price + tax".Length, "(");
        Assert.NotNull(plan);
        Assert.Equal("var total = (price + tax);", text.Remove(plan.Edit.Start, plan.Edit.Length).Insert(plan.Edit.Start, plan.Edit.NewText));
        Assert.Equal(start + "(price + tax)".Length, plan.CaretOffset);
        Assert.Null(CSharpTypingService.Surround(text, start, 5, ";"));
        Assert.Null(CSharpTypingService.Surround("// price", 3, 5, "("));
    }

    [Fact]
    public void EnterAfterAStatementThatBeganEarlierReturnsToWhereItBegan()
    {
        // A braceless body, a wrapped call and a chain all end the statement that started further up and further left.
        Assert.Equal("    if (ready)\n        Run();\n    |", Type("    if (ready)\n        Run();|", "\n"));
        Assert.Equal("    var total = Sum(\n        first,\n        second);\n    |", Type("    var total = Sum(\n        first,\n        second);|", "\n"));
        Assert.Equal("    var names = people\n        .Select(p => p.Name)\n        .ToList();\n    |", Type("    var names = people\n        .Select(p => p.Name)\n        .ToList();|", "\n"));
        Assert.Equal("    if (a)\n        if (b)\n            Run();\n    |", Type("    if (a)\n        if (b)\n            Run();|", "\n"));
        // A statement on one line, one inside a block, and the statements of a case section stay where they are.
        Assert.Null(Type("    Run();\n    Stop();|", "\n"));
        Assert.Null(Type("    Run(() =>\n    {\n        Stop();|", "\n"));
        Assert.Null(Type("    switch (x)\n    {\n        case 1:\n            Run();|", "\n"));
        Assert.Null(Type("    for (int i = 0; i < n; i++) Run();|", "\n"));
    }

    [Fact]
    public void EnterAfterALineThatGoesOnIndentsItsContinuation()
    {
        Assert.Equal("    var total =\n        |", Type("    var total =|", "\n"));
        Assert.Equal("    public int Count =>\n        |", Type("    public int Count =>|", "\n"));
        Assert.Equal("    Run(\n        |)", Type("    Run(|)", "\n"));
        Assert.Equal("    var ok = ready &&\n        |", Type("    var ok = ready &&|", "\n"));
        Assert.Equal("        case 1:\n            |", Type("        case 1:|", "\n"));
        Assert.Equal("        default:\n            |", Type("        default:|", "\n"));
        // Later lines of the same statement keep the indentation they have.
        Assert.Null(Type("    var total =\n        first +|", "\n"));
    }

    [Fact]
    public void EnterInsideADocumentationCommentContinuesIt()
    {
        Assert.Equal("    /// <summary>\n    /// |", Type("    /// <summary>|", "\n"));
        Assert.Equal("    /// Adds\n    /// |tax.", Type("    /// Adds|tax.", "\n"));
        Assert.Null(Type("    // a note|", "\n"));
    }

    [Fact]
    public void ClosingBraceOnABlankLineLinesUpWithItsOpeningLine()
    {
        Assert.Equal("    void M()\n    {\n        Run();\n    }|", Type("    void M()\n    {\n        Run();\n        |", "}"));
        Assert.Null(Type("    {\n    |", "}"));
    }

    [Theory]
    [InlineData("var s = \"{|")]
    [InlineData("// {|")]
    [InlineData("/* {| */")]
    [InlineData("var s = @\"{|\";")]
    [InlineData("var s = @\"{|")]
    [InlineData("var s = \"\"\"\n    {|")]
    public void StringsAndCommentsKeepTheDefaultBehaviour(string marked) => Assert.Null(Type(marked, "\n"));

    [Fact]
    public void BracesInsideStringsDoNotCountAsBlocks()
        => Assert.Equal("    void M()\n    {\n        var s = \"}\";\n    }|", Type("    void M()\n    {\n        var s = \"}\";\n        |", "}"));

    [Fact]
    public void AClosedStringBeforeTheCaretLeavesItInCode()
        => Assert.Equal("    if (name == \"x\")\n        |", Type("    if (name == \"x\")|", "\n"));

    [Fact]
    public void UnterminatedVerbatimStringKeepsItsWhitespaceWhenAClosingBraceIsTyped()
        => Assert.Null(Type("void M()\n{\n    var s = @\"\n        |", "}"));

    /// <summary>The comment that the third slash typed at the | in <paramref name="marked"/> writes; null when it is only a slash.</summary>
    private static string? Document(string marked)
    {
        var caret = marked.IndexOf('|');
        var text = marked.Remove(caret, 1);
        var plan = CSharpTypingService.Document(text, caret, "\n");
        return plan is null ? null : text.Remove(plan.Edit.Start, plan.Edit.Length).Insert(plan.Edit.Start, plan.Edit.NewText).Insert(plan.CaretOffset, "|");
    }

    [Theory]
    [InlineData("void Run(int count, string? name = \"a, b\") { }", "<param name=\"count\"></param>;<param name=\"name\"></param>")]
    [InlineData("public async Task<int> Load<T, TKey>(Dictionary<T, TKey> map, (int, int) range) where T : class => 1;",
        "<typeparam name=\"T\"></typeparam>;<typeparam name=\"TKey\"></typeparam>;<param name=\"map\"></param>;<param name=\"range\"></param>;<returns></returns>")]
    [InlineData("[Obsolete(\"no\")]\n    internal C(ref int @class) : base(1) { }", "<param name=\"class\"></param>")]
    [InlineData("(int X, int Y) Size() => (1, 2);", "<returns></returns>")]
    [InlineData("int this[int index, params string[] rest] => 1;", "<param name=\"index\"></param>;<param name=\"rest\"></param>;<returns></returns>")]
    [InlineData("static C operator +(C a, C b) => a;", "<param name=\"a\"></param>;<param name=\"b\"></param>;<returns></returns>")]
    [InlineData("delegate void Moved<in T>(T from);", "<typeparam name=\"T\"></typeparam>;<param name=\"from\"></param>")]
    [InlineData("record struct Point<T>(T X, T Y);", "<typeparam name=\"T\"></typeparam>;<param name=\"X\"></param>;<param name=\"Y\"></param>")]
    [InlineData("List<int> Names { get; } = [];", "")]
    [InlineData("private readonly Func<int, string> _name = n => \"\";", "")]
    [InlineData("event EventHandler<int>? Changed;", "")]
    [InlineData("enum Kind { One }", "")]
    [InlineData("~C() { }", "")]
    public void ThreeSlashesDescribeWhatTheDeclarationTakesAndGives(string declaration, string tags)
    {
        var lines = tags.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(tag => "    /// " + tag + "\n");
        Assert.Equal($"class C\n{{\n    /// <summary>\n    /// |\n    /// </summary>\n{string.Concat(lines)}    {declaration}\n}}",
            Document($"class C\n{{\n    //|\n    {declaration}\n}}"));
    }

    [Fact]
    public void ThreeSlashesWorkOnTypesAndEnumMembersToo()
    {
        Assert.StartsWith("namespace N;\n/// <summary>\n/// |\n/// </summary>\npublic", Document("namespace N;\n//|\npublic sealed class C { }"));
        Assert.StartsWith("enum E\n{\n    One,\n    /// <summary>\n    /// |\n", Document("enum E\n{\n    One,\n    //|\n    Two = 2,\n}"));
    }

    [Theory]
    [InlineData("class C\n{\n    void M()\n    {\n        //|\n        Run(1);\n    }\n}")]
    [InlineData("class C\n{\n    //|\n}")]
    [InlineData("//|\nusing System;")]
    [InlineData("//|\nnamespace N;")]
    [InlineData("class C\n{\n    int a; //|\n    int b;\n}")]
    [InlineData("class C\n{\n    //|\n    /// <summary>Has one.</summary>\n    int b;\n}")]
    [InlineData("class C\n{\n    /// <summary>Has one.</summary>\n    //|\n    int b;\n}")]
    [InlineData("class C\n{\n    //| note\n    int b;\n}")]
    [InlineData("class C\n{\n    ///|\n    int b;\n}")]
    public void ThreeSlashesStayThreeSlashesElsewhere(string marked) => Assert.Null(Document(marked));

    [Fact]
    public void ThreeSlashesFollowTheFilesOwnComments()
    {
        const string One = "    /// <summary>One.</summary>\n    int a;\n";
        Assert.Equal($"class C\n{{\n{One}    /// <summary>|</summary>\n    /// <param name=\"x\"></param>\n    void M(int x) {{ }}\n}}",
            Document($"class C\n{{\n{One}    //|\n    void M(int x) {{ }}\n}}"));
        // Three summaries and no tag for a parameter: this file does not describe them.
        Assert.Equal($"class C\n{{\n{One}{One}{One}    /// <summary>|</summary>\n    void M(int x) {{ }}\n}}",
            Document($"class C\n{{\n{One}{One}{One}    //|\n    void M(int x) {{ }}\n}}"));
    }

    [Fact]
    public void EnterInsideAStringMakesTwo()
    {
        Assert.Equal("    var s = \"one \" +\n        \"|two\";", Type("    var s = \"one |two\";", "\n"));
        Assert.Equal("    var s = $\"{a} {{ \" +\n        $\"|{b}\";", Type("    var s = $\"{a} {{ |{b}\";", "\n"));
        // A string inside the braces of another does not end it.
        Assert.Equal("var s = $\"{d[\"k\"]} and\" +\n    $\"| {y}\";", Type("var s = $\"{d[\"k\"]} and| {y}\";", "\n"));
        Assert.Equal("var s = \"caf\\u00e9\" +\n    \"|s\" + x;", Type("var s = \"caf\\u00e9|s\" + x;", "\n"));
        Assert.Equal("var b = \"one\" +\n    \"| two\" != x;", Type("var b = \"one| two\" != x;", "\n"));
        // A line that is already part of the longer string keeps its indentation.
        Assert.Equal("        \"two \" +\n        \"|three\";", Type("        \"two |three\";", "\n"));
    }

    [Theory]
    [InlineData("var s = @\"one |two\";")]
    [InlineData("var s = \"\"\"\n one |two\n\"\"\";")]
    [InlineData("var s = \"one\\|n\";")]
    [InlineData("var s = $\"one {na|me}\";")]
    [InlineData("var s = $\"one {|{\";")]
    [InlineData("var s = \"one |two\".Length;")]
    [InlineData("var s = \"one| two\"\n    .Replace(\"o\", \"0\");")]
    [InlineData("var s = \"one| two\" // note\n    .Trim();")]
    [InlineData("var s = \"one| two\" switch { _ => 1 };")]
    [InlineData("var s = \"one| two\"u8;")]
    [InlineData("var s = \"caf\\u00|e9\";")]
    [InlineData("var s = \"\\x4|1\";")]
    [InlineData("var s = $\"{d[\"k\"]|}\";")]
    [InlineData("var s = $\"{d[\"k|ey\"]}\";")]
    [InlineData("var s = \"one |two")]
    public void EnterLeavesOtherStringsToTheEditor(string marked) => Assert.Null(Type(marked, "\n"));
}
