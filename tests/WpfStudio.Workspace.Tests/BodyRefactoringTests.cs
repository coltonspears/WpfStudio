using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

public sealed class BodyRefactoringTests
{
    [Theory]
    [InlineData("class C { int $$M() { return 42; } }", "int M() => 42;")]
    [InlineData("class C { void $$M() { System.Console.WriteLine(); } }", "void M() => System.Console.WriteLine();")]
    [InlineData("class C { int $$M() { throw new System.Exception(); } }", "int M() => throw new System.Exception();")]
    [InlineData("class C { int x; int $$P { get { return x; } } }", "int P => x;")]
    [InlineData("class C { int x; int P { get { return x; } $$set { x = value; } } }", "set => x = value;")]
    [InlineData("class C { int x; public C(int v) $${ x = v; } }", "public C(int v) => x = v;")]
    [InlineData("class C { async System.Threading.Tasks.Task $$M() { await System.Threading.Tasks.Task.Yield(); } }", "async System.Threading.Tasks.Task M() => await System.Threading.Tasks.Task.Yield();")]
    public async Task ExpressionBodyReplacesASingleStatementBody(string source, string expected)
    {
        var text = await ApplyAsync(source, BodyRefactoringKinds.ExpressionBody);
        Assert.True(text.Contains(expected, StringComparison.Ordinal), text);
    }

    [Theory]
    [InlineData("class C { int $$M() { var a = 1; return a; } }")]
    [InlineData("class C { int $$M() { return 1; // why\n } }")]
    [InlineData("class C { int x; int $$P { get { return x; } set { x = value; } } }")]
    public async Task ExpressionBodyRefusesWhatWouldLoseCode(string source)
    {
        using var fixture = RoslynFixture.Create(source);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.ExpressionBody, fixture.Position, 0, null));
    }

    [Theory]
    [InlineData("class C { int $$M() => 42; }", "return 42;")]
    [InlineData("class C { void $$M() => System.Console.WriteLine(); }", "System.Console.WriteLine();")]
    [InlineData("class C { int $$M() => throw new System.Exception(); }", "throw new System.Exception();")]
    [InlineData("class C { int x; int $$P => x; }", "get")]
    [InlineData("class C { int x; int P { $$get => x; set => x = value; } }", "return x;")]
    public async Task BlockBodyWritesTheStatementTheExpressionStoodFor(string source, string expected)
    {
        var text = await ApplyAsync(source, BodyRefactoringKinds.BlockBody);
        Assert.True(text.Contains(expected, StringComparison.Ordinal) && !text.Contains("=> " + expected.TrimEnd(';'), StringComparison.Ordinal), text);
        Assert.DoesNotContain("$$", text);
    }

    [Fact]
    public async Task BlockBodyOfAPropertyBecomesAGetter()
    {
        var text = await ApplyAsync("class C { int x; int $$P => x; }", BodyRefactoringKinds.BlockBody);
        Assert.Matches(@"int P\s*\{\s*get\s*\{\s*return x;\s*\}\s*\}", text);
    }

    [Theory]
    [InlineData("if (a == 1) { A(); } else { B(); }", "if (a != 1)", "B();", "A();")]
    [InlineData("if (a < 1 && b) { A(); } else { B(); }", "if (a >= 1 || !b)", "B();", "A();")]
    [InlineData("if (!(s is null)) { A(); } else { B(); }", "if (s is null)", "B();", "A();")]
    [InlineData("if (s is not null) { A(); } else { B(); }", "if (s is null)", "B();", "A();")]
    [InlineData("if (d < 1.0) { A(); } else { B(); }", "if (!(d < 1.0))", "B();", "A();")]
    [InlineData("if (b || a > 2) { A(); } else { B(); }", "if (!b && a <= 2)", "B();", "A();")]
    [InlineData("if (a is 1 or 2) { A(); } else { B(); }", "if (a is not (1 or 2))", "B();", "A();")]
    [InlineData("if (a is > 0 and < 5) { A(); } else { B(); }", "if (a is not (> 0 and < 5))", "B();", "A();")]
    [InlineData("if (a is not 1 or 2) { A(); } else { B(); }", "if (a is not (not 1 or 2))", "B();", "A();")]
    [InlineData("if (a is not (1 or 2)) { A(); } else { B(); }", "if (a is 1 or 2)", "B();", "A();")]
    [InlineData("if (s is string) { A(); } else { B(); }", "if (s is not string)", "B();", "A();")]
    [InlineData("if (b ? a > 1 : a < 0) { A(); } else { B(); }", "if (!(b ? a > 1 : a < 0))", "B();", "A();")]
    [InlineData("if (b = a > 1) { A(); } else { B(); }", "if (!(b = a > 1))", "B();", "A();")]
    [InlineData("if (!(b && a > 1)) { A(); } else { B(); }", "if (b && a > 1)", "B();", "A();")]
    [InlineData("if (b && (a is 1 or 2)) { A(); } else { B(); }", "if (!b || a is not (1 or 2))", "B();", "A();")]
    [InlineData("if (v == w) { A(); } else { B(); }", "if (!(v == w))", "B();", "A();")]
    [InlineData("if ((v, a) == (w, 1)) { A(); } else { B(); }", "if (!((v, a) == (w, 1)))", "B();", "A();")]
    public async Task InvertIfSwapsTheBranchesAndNegatesTheCondition(string statement, string condition, string first, string second)
    {
        var text = await ApplyAsync("class C { void A() { } void B() { } void M(int a, bool b, string s, double d, V v, V w) { $$" + statement + " } }\n"
            + "class V { public static bool operator ==(V? x, V? y) => true; public static bool operator !=(V? x, V? y) => true; public override bool Equals(object? o) => true; public override int GetHashCode() => 0; }", BodyRefactoringKinds.InvertIf);
        Assert.True(text.Contains(condition, StringComparison.Ordinal), text);
        var body = text[text.IndexOf(condition, StringComparison.Ordinal)..];
        Assert.True(body.IndexOf(first, StringComparison.Ordinal) < body.IndexOf(second, StringComparison.Ordinal), text);
    }

    [Fact]
    public async Task InvertIfAtTheEndOfAVoidMethodBecomesAnEarlyReturn()
    {
        var text = await ApplyAsync("class C { void A() { } void M(bool ok) { A(); $$if (ok) { A(); A(); } } }", BodyRefactoringKinds.InvertIf);
        Assert.Matches(@"if \(!ok\) return;\s*A\(\);\s*A\(\);\s*\}", text);
    }

    [Fact]
    public async Task InvertIfAtTheEndOfALoopBecomesContinueAndBack()
    {
        var text = await ApplyAsync("class C { void A(int i) { } void M(int[] items) { foreach (var i in items) { $$if (i > 0) { A(i); } } } }", BodyRefactoringKinds.InvertIf);
        Assert.Matches(@"if \(i <= 0\) continue;\s*A\(i\);", text);
        var back = await ApplyAsync("class C { void A(int i) { } void M(int[] items) { foreach (var i in items) { $$if (i <= 0) continue; A(i); A(i); } } }", BodyRefactoringKinds.InvertIf);
        Assert.Matches(@"if \(i > 0\)\s*\{\s*A\(i\);\s*A\(i\);\s*\}", back);
    }

    [Theory]
    [InlineData("class C { int M(bool a) { $$if (a) { return 1; } return 2; } }")]
    [InlineData("class C { void A() { } void M(bool a, bool b) { $$if (a) A(); else if (b) A(); } }")]
    public async Task InvertIfRefusesWhatItCannotKeepEquivalent(string source)
    {
        using var fixture = RoslynFixture.Create(source);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.InvertIf, fixture.Position, 0, null));
    }

    [Fact]
    public async Task IntroduceParameterPassesTheExpressionFromEveryCall()
    {
        const string source = "class C { const int Limit = 10; int M(int a) { return a * Limit + a; } int Use() => M(2) + M(a: 3 + 1); }";
        using var fixture = RoslynFixture.Create(source);
        var start = source.IndexOf("a * Limit", StringComparison.Ordinal);
        var outcome = await CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, start, "a * Limit".Length, "scaled");
        var text = (await outcome.Solution.GetDocument(fixture.Document.Id)!.GetTextAsync()).ToString();
        Assert.True(text.Contains("int M(int a, int scaled) { return scaled + a; }", StringComparison.Ordinal), text);
        Assert.True(text.Contains("M(2, 2 * Limit) + M(a: 3 + 1, scaled: (3 + 1) * Limit)", StringComparison.Ordinal), text);
        Assert.DoesNotContain(outcome.Warnings, warning => warning.Contains("new error", StringComparison.Ordinal));
    }

    [Fact]
    public async Task IntroduceParameterRefusesLocalsAndOtherObjects()
    {
        const string source = "class C { int f; int M() { var x = 1; return x + 2 + f; } static int Use(C c) => c.M(); }";
        using var fixture = RoslynFixture.Create(source);
        var local = await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, source.IndexOf("x + 2", StringComparison.Ordinal), "x + 2".Length, null));
        Assert.Contains("local 'x'", local.Message);
        var field = await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, source.IndexOf("x + 2 + f", StringComparison.Ordinal) + 8, 1, null));
        Assert.Contains("another object", field.Message);
    }

    [Fact]
    public async Task IntroduceParameterSuggestsANameFromTheExpression()
    {
        const string source = "class Settings { public static int Timeout => 5; } class C { int M() => Settings.Timeout * 2; int Use() => M(); }";
        using var fixture = RoslynFixture.Create(source);
        var outcome = await CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, source.IndexOf("Settings.Timeout *", StringComparison.Ordinal), "Settings.Timeout".Length, null);
        var text = (await outcome.Solution.GetDocument(fixture.Document.Id)!.GetTextAsync()).ToString();
        Assert.True(text.Contains("int M(int timeout) => timeout * 2;", StringComparison.Ordinal) && text.Contains("M(Settings.Timeout)", StringComparison.Ordinal), text);
    }

    [Fact]
    public async Task IntroduceParameterDoesNotEvaluateACallsArgumentTwice()
    {
        const string source = "class C { int n; int Next() => ++n; int M(int a) => a * 2; int Use() => M(Next()); }";
        using var fixture = RoslynFixture.Create(source);
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, source.IndexOf("a * 2", StringComparison.Ordinal), "a * 2".Length, "twice"));
        Assert.Contains("Next()", problem.Message);
        const string indexed = "class C { int[] items = [1]; int M(int a) => a * 2; int Use() => M(items[0]); }";
        using var element = RoslynFixture.Create(indexed);
        var again = await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(element.Document, BodyRefactoringKinds.IntroduceParameter, indexed.IndexOf("a * 2", StringComparison.Ordinal), "a * 2".Length, "twice"));
        Assert.Contains("second time", again.Message);
    }

    [Fact]
    public async Task IntroduceParameterWarnsWhenStateIsNowReadBeforeTheBodyRuns()
    {
        const string source = "class C { int f; int M(int a) { if (a > 0) return f * 2; return 0; } int Use() => M(1); }";
        using var fixture = RoslynFixture.Create(source);
        var outcome = await CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, source.IndexOf("f * 2", StringComparison.Ordinal), "f * 2".Length, "doubled");
        Assert.Contains(outcome.Warnings, warning => warning.Contains("now runs once at each call", StringComparison.Ordinal));
        var text = (await outcome.Solution.GetDocument(fixture.Document.Id)!.GetTextAsync()).ToString();
        Assert.True(text.Contains("M(1, f * 2)", StringComparison.Ordinal), text);
    }

    [Fact]
    public async Task IntroduceParameterKeepsSimpleArgumentsAndRefusesMovedReads()
    {
        const string source = "class C { const int K = 3; int f; int M(int a, int b) => a * b + K; int Use(int x) { var y = 2; return M(x, y) + M(this.f, K) + M(x, y = 4); } }";
        using var fixture = RoslynFixture.Create(source);
        // M(x, y = 4) would read y after the assignment the call makes.
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, source.IndexOf("a * b", StringComparison.Ordinal), "a * b".Length, "product"));
        Assert.Contains("y = 4", problem.Message);
        const string simple = "class C { const int K = 3; int f; int M(int a, int b) => a * b + K; int Use(int x) { var y = 2; return M(x, y) + M(this.f, K); } }";
        using var ok = RoslynFixture.Create(simple);
        var outcome = await CSharpBodyRefactorings.ApplyAsync(ok.Document, BodyRefactoringKinds.IntroduceParameter, simple.IndexOf("a * b", StringComparison.Ordinal), "a * b".Length, "product");
        var text = (await outcome.Solution.GetDocument(ok.Document.Id)!.GetTextAsync()).ToString();
        Assert.True(text.Contains("M(x, y, x * y) + M(this.f, K, this.f * K)", StringComparison.Ordinal), text);
    }

    [Fact]
    public async Task IntroduceParameterRefusesNamesThatMeanSomethingElseAtTheCall()
    {
        const string source = "class C { public const int Limit = 10; public static int M(int a) => a * Limit; }\nclass D { const int Limit = 99; int Use() => C.M(2); }";
        using var fixture = RoslynFixture.Create(source);
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, source.IndexOf("a * Limit", StringComparison.Ordinal), "a * Limit".Length, "scaled"));
        Assert.Contains("Limit", problem.Message);
    }

    [Fact]
    public async Task IntroduceParameterRefusesAParameterTheBodyChangesFirst()
    {
        const string source = "class C { int M(int a) { a = a + 1; return a * 2; } int Use() => M(1); }";
        using var fixture = RoslynFixture.Create(source);
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, source.IndexOf("a * 2", StringComparison.Ordinal), "a * 2".Length, "twice"));
        Assert.Contains("'a'", problem.Message);
    }

    [Fact]
    public async Task IntroduceParameterRefusesANameTheBodyAlreadyReads()
    {
        const string source = "class C { int scaled; int M(int a) => a * 2 + scaled; int Use() => M(1); }";
        using var fixture = RoslynFixture.Create(source);
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => CSharpBodyRefactorings.ApplyAsync(fixture.Document, BodyRefactoringKinds.IntroduceParameter, source.IndexOf("a * 2", StringComparison.Ordinal), "a * 2".Length, "scaled"));
        Assert.Contains("'scaled'", problem.Message);
    }

    private static async Task<string> ApplyAsync(string source, string kind)
    {
        using var fixture = RoslynFixture.Create(source);
        var outcome = await CSharpBodyRefactorings.ApplyAsync(fixture.Document, kind, fixture.Position, 0, null);
        Assert.DoesNotContain(outcome.Warnings, warning => warning.Contains("new error", StringComparison.Ordinal));
        return (await outcome.Solution.GetDocument(fixture.Document.Id)!.GetTextAsync()).ToString();
    }
}
