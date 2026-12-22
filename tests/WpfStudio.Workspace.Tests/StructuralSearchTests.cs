using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Structural search and replace over small in-memory solutions: reading patterns, matching, constraints, scope and rewriting.</summary>
public sealed class StructuralSearchTests
{
    private static readonly IReadOnlyList<MetadataReference> PlatformReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "WpfStudio.StructuralSearch");

    /// <summary>A solution with one project per entry, each file named by its key.</summary>
    private static Solution Solution(params (string Project, string File, string Text)[] files)
    {
        var workspace = new AdhocWorkspace();
        var solution = workspace.CurrentSolution;
        foreach (var group in files.GroupBy(file => file.Project))
        {
            var id = ProjectId.CreateNewId();
            solution = solution.AddProject(ProjectInfo.Create(id, VersionStamp.Create(), group.Key, group.Key, LanguageNames.CSharp,
                filePath: Path.Combine(Folder, group.Key, group.Key + ".csproj"),
                parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
                compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
                metadataReferences: PlatformReferences));
            foreach (var file in group)
            {
                var path = Path.Combine(Folder, group.Key, file.File);
                solution = solution.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(id), file.File,
                    loader: TextLoader.From(TextAndVersion.Create(SourceText.From(file.Text), VersionStamp.Create(), path)), filePath: path));
            }
        }
        return solution;
    }

    private static Solution One(string source) => Solution(("App", "Code.cs", source));

    private static string PathOf(string project, string file) => Path.Combine(Folder, project, file);

    private static Task<StructuralSearchResult> FindAsync(Solution solution, string pattern, IReadOnlyList<StructuralSearchPlaceholder>? placeholders = null,
        string? path = null, string? project = null, bool prefilter = true, int limit = 2000, string? replacement = null, CancellationToken token = default) =>
        StructuralSearchRunner.FindAsync(new(1, pattern, replacement, placeholders, path, project, limit), StructuralSearchRunner.Documents(solution, path, project),
            solution.Projects, prefilter, token);

    private static async Task<IReadOnlyList<string>> MatchedAsync(string source, string pattern, params StructuralSearchPlaceholder[] placeholders)
    {
        var result = await FindAsync(One(source), pattern, placeholders);
        Assert.True(result.Analysis.CanSearch, result.Analysis.PatternError);
        return [.. result.Matches.Select(match => source.Substring(match.Start, match.Length))];
    }

    private static async Task<(string Text, StructuralSearchReplaceResult Result)> ReplaceAsync(string source, string pattern, string replacement,
        IReadOnlyList<StructuralSearchPlaceholder>? placeholders = null, IReadOnlyList<StructuralSearchTarget>? targets = null, Solution? solution = null)
    {
        solution ??= One(source);
        var result = await StructuralSearchRunner.ReplaceAsync(new(new(1, pattern, replacement, placeholders), targets), StructuralSearchRunner.Documents(solution, null, null),
            _ => 0, CancellationToken.None);
        Assert.Null(result.Error);
        var edit = result.Edit!.Documents.SingleOrDefault();
        if (edit is null) return (source, result);
        var before = (await solution.GetDocument(solution.GetDocumentIdsWithFilePath(edit.Path)[0])!.GetTextAsync()).ToString();
        return (Apply(before, edit.Edits), result);
    }

    private static string Apply(string text, IReadOnlyList<TextEdit> edits)
    {
        foreach (var edit in edits.OrderByDescending(edit => edit.Start)) text = text[..edit.Start] + edit.NewText + text[(edit.Start + edit.Length)..];
        return text;
    }

    private static string Method(string body) => "using System;\nusing System.Collections.Generic;\nusing System.Linq;\nusing System.Threading.Tasks;\n\nclass C\n{\n    void M(object a, object b, object c, IEnumerable<int> s, Task<int> task, string text)\n    {\n"
        + string.Join("\n", body.Split('\n').Select(line => line.Length == 0 ? line : "        " + line)) + "\n    }\n}\n";

    // ------------------------------------------------------------------ reading patterns

    [Theory]
    [InlineData("$x$ == null", "an expression")]
    [InlineData("Console.WriteLine($args$)", "an expression")]
    [InlineData("Console.WriteLine($args$);", "statements")]
    [InlineData("if ($c$) return true; else return false;", "statements")]
    [InlineData("var $v$ = $e$; return $v$;", "statements")]
    [InlineData("async void $m$($args$) { $body$ }", "a member declaration")]
    [InlineData("public int $P$ { get; set; }", "a member declaration")]
    [InlineData("catch (Exception $e$) { }", "a catch clause")]
    [InlineData("new List<$T$>()", "an expression")]
    public void APatternIsReadAsTheFirstShapeThatFits(string pattern, string readAs)
    {
        var (analysis, query) = StructuralSearchQuery.Read(new(1, pattern));
        Assert.Null(analysis.PatternError);
        Assert.NotNull(query);
        Assert.Equal(readAs, analysis.ReadAs);
    }

    [Theory]
    [InlineData("$x$ ==", "line 1, column 7")]
    [InlineData("if ($c$)\n  return true\nelse return false;", "line 2, column 14")]
    [InlineData("Foo(", "line 1, column 5")]
    public void AnUnreadablePatternSaysWhereWithTheTextAsTyped(string pattern, string position)
    {
        var (analysis, query) = StructuralSearchQuery.Read(new(1, pattern));
        Assert.Null(query);
        Assert.Contains(position, analysis.PatternError, StringComparison.Ordinal);
        Assert.DoesNotContain(StructuralSearchPattern.Prefix, analysis.PatternError, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("$x$")]
    [InlineData("($x$)")]
    [InlineData("$a$; $b$;")]
    [InlineData("  ")]
    public void APatternOfOnlyPlaceholdersOrNothingIsRefused(string pattern)
    {
        var (analysis, query) = StructuralSearchQuery.Read(new(1, pattern));
        Assert.Null(query);
        Assert.NotNull(analysis.PatternError);
    }

    [Fact]
    public void PlaceholdersAreClassifiedByWhereTheyStand()
    {
        var (analysis, _) = StructuralSearchQuery.Read(new(1, "async void $m$($args$) { $body$ }"));
        var kinds = analysis.Placeholders.ToDictionary(item => item.Name);
        Assert.Equal([StructuralSearchPlaceholderKind.Identifier], kinds["m"].Possible);
        Assert.Equal(StructuralSearchPlaceholderKind.Arguments, kinds["args"].Kind);
        Assert.Equal(StructuralSearchPlaceholderKind.Statements, kinds["body"].Kind);

        var (call, _) = StructuralSearchQuery.Read(new(1, "Log($first$, $rest$)"));
        Assert.All(call.Placeholders, item => Assert.Equal(StructuralSearchPlaceholderKind.Expression, item.Kind));
        Assert.Contains(StructuralSearchPlaceholderKind.Arguments, call.Placeholders[1].Possible);

        var (sole, _) = StructuralSearchQuery.Read(new(1, "string.Format($args$)"));
        Assert.Equal(StructuralSearchPlaceholderKind.Arguments, sole.Placeholders.Single().Kind);

        var (type, _) = StructuralSearchQuery.Read(new(1, "new List<$T$>()"));
        Assert.Equal(StructuralSearchPlaceholderKind.Type, type.Placeholders.Single().Kind);
        Assert.Equal([StructuralSearchPlaceholderKind.Type, StructuralSearchPlaceholderKind.Identifier], type.Placeholders.Single().Possible);

        var (member, _) = StructuralSearchQuery.Read(new(1, "$x$.$name$()"));
        Assert.Equal([StructuralSearchPlaceholderKind.Identifier], member.Placeholders[1].Possible);
    }

    [Fact]
    public void AKindThatIsNotPossibleWhereThePlaceholderStandsIsIgnored()
    {
        var (analysis, _) = StructuralSearchQuery.Read(new(1, "$x$ == null", Placeholders: [new("x", StructuralSearchPlaceholderKind.Statements)]));
        Assert.Equal(StructuralSearchPlaceholderKind.Expression, analysis.Placeholders.Single().Kind);
    }

    [Fact]
    public void APlaceholderUsedAsTwoIncompatibleKindsIsRefused()
    {
        var (analysis, query) = StructuralSearchQuery.Read(new(1, "{ $x$ } $x$.Foo();"));
        Assert.Null(query);
        Assert.Contains("$x$", analysis.PatternError, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("$x$ is null", null)]
    [InlineData("$y$ is null", "$y$ is not in the pattern")]
    [InlineData("$x$ is", "line 1, column 7")]
    [InlineData("return $x$;", "Could not be read as an expression")]
    public void AReplacementThatWouldNotParseIsRefusedBeforeAnySearch(string replacement, string? problem)
    {
        var (analysis, query) = StructuralSearchQuery.Read(new(1, "$x$ == null", replacement));
        if (problem is null)
        {
            Assert.Null(analysis.ReplacementError);
            Assert.NotNull(query);
            return;
        }
        Assert.Null(query);
        Assert.Contains(problem, analysis.ReplacementError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ARefusedReplacementSearchesNothing()
    {
        var result = await FindAsync(One(Method("if (a == null) { }")), "$x$ == null", replacement: "$x$ is");
        Assert.Empty(result.Matches);
        Assert.Equal(0, result.FilesSearched);
        Assert.NotNull(result.Analysis.ReplacementError);
    }

    [Fact]
    public void AnInvalidTextRuleIsReported()
    {
        var (analysis, query) = StructuralSearchQuery.Read(new(1, "$x$ == null", Placeholders: [new("x", StructuralSearchPlaceholderKind.Expression, TextPattern: "([")]));
        Assert.Null(query);
        Assert.Contains("regular expression", analysis.PatternError, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ the examples

    [Fact]
    public async Task EqualsNullFindsEveryComparisonWithNullWhateverIsCompared()
    {
        var matched = await MatchedAsync(Method("if (a == null) { }\nvar d = (b.ToString() == null);\nvar e = null == c;\nvar f = a != null;"), "$x$ == null");
        Assert.Equal(["a == null", "b.ToString() == null"], matched);
    }

    [Fact]
    public async Task EqualsNullIsRewrittenAsIsNull()
    {
        var (text, result) = await ReplaceAsync(Method("if (a == null) { }\nvar d = !(b.ToString() == null);"), "$x$ == null", "$x$ is null");
        Assert.Contains("if (a is null) { }", text, StringComparison.Ordinal);
        Assert.Contains("!(b.ToString() is null)", text, StringComparison.Ordinal);
        Assert.Equal(2, result.Replaced);
    }

    [Fact]
    public async Task ConditionalOnNullBecomesCoalesceWhenBothSidesAreTheSame()
    {
        var source = Method("var d = a != null ? a : b;\nvar e = a != null ? b : c;\nvar f = a.ToString() != null ? a.ToString() : \"\";");
        Assert.Equal(["a != null ? a : b", "a.ToString() != null ? a.ToString() : \"\""], await MatchedAsync(source, "$x$ != null ? $x$ : $y$"));
        var (text, _) = await ReplaceAsync(source, "$x$ != null ? $x$ : $y$", "$x$ ?? $y$");
        Assert.Contains("var d = a ?? b;", text, StringComparison.Ordinal);
        Assert.Contains("var e = a != null ? b : c;", text, StringComparison.Ordinal);
        Assert.Contains("var f = a.ToString() ?? \"\";", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IfReturnTrueElseReturnFalseBecomesReturnOfTheCondition()
    {
        var source = Method("if (a is string) return true; else return false;\nif (b == c)\n{\n    return true;\n}\nelse\n{\n    return false;\n}\nif (c is null) return false; else return true;");
        var matched = await MatchedAsync(source, "if ($c$) return true; else return false;");
        Assert.Equal(2, matched.Count);
        var (text, _) = await ReplaceAsync(source, "if ($c$) return true; else return false;", "return $c$;");
        Assert.Contains("return a is string;", text, StringComparison.Ordinal);
        Assert.Contains("return b == c;", text, StringComparison.Ordinal);
        Assert.Contains("if (c is null) return false; else return true;", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CountGreaterThanZeroBecomesAny()
    {
        var source = Method("var d = s.Count() > 0;\nvar e = s.Where(x => x > 1).Count() > 0;\nvar f = s.Count() > 1;");
        Assert.Equal(2, (await MatchedAsync(source, "$s$.Count() > 0")).Count);
        var (text, _) = await ReplaceAsync(source, "$s$.Count() > 0", "$s$.Any()");
        Assert.Contains("var d = s.Any();", text, StringComparison.Ordinal);
        Assert.Contains("var e = s.Where(x => x > 1).Any();", text, StringComparison.Ordinal);
        Assert.Contains("var f = s.Count() > 1;", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StringFormatWithAnyArgumentsIsFound()
    {
        var matched = await MatchedAsync(Method("var d = string.Format(\"{0}\", a);\nvar e = string.Format(\"x\");\nvar f = String.Format(\"{0}\", a);\nvar g = string.Concat(a, b);"), "string.Format($args$)");
        Assert.Equal(["string.Format(\"{0}\", a)", "string.Format(\"x\")"], matched);
    }

    [Fact]
    public async Task ConsoleWriteLineWithAnyArgumentsIncludingNoneIsFound()
    {
        var matched = await MatchedAsync(Method("Console.WriteLine();\nConsole.WriteLine(a);\nConsole.WriteLine(\"{0} {1}\", a, b);\nConsole.Write(a);"), "Console.WriteLine($args$)");
        Assert.Equal(3, matched.Count);
    }

    [Fact]
    public async Task ResultIsFoundOnlyOnTasksWhenTheTypeConstraintAsksForIt()
    {
        var source = "using System.Threading.Tasks;\nclass Box { public int Result; }\nclass C\n{\n    void M(Task<int> task, Task plain, Box box)\n    {\n        var a = task.Result;\n        var b = box.Result;\n    }\n}\n";
        var all = await MatchedAsync(source, "$x$.Result");
        Assert.Equal(2, all.Count);
        var tasks = await MatchedAsync(source, "$x$.Result", new StructuralSearchPlaceholder("x", StructuralSearchPlaceholderKind.Expression, TypeName: "System.Threading.Tasks.Task"));
        Assert.Equal(["task.Result"], tasks);
    }

    [Fact]
    public async Task NewListBecomesACollectionExpression()
    {
        var source = Method("List<int> d = new List<int>();\nList<string> e = new List<string> { \"a\" };\nList<int> f = new List<int>(4);");
        Assert.Equal(["new List<int>()"], await MatchedAsync(source, "new List<$T$>()"));
        var (text, _) = await ReplaceAsync(source, "new List<$T$>()", "[]");
        Assert.Contains("List<int> d = [];", text, StringComparison.Ordinal);
        Assert.Contains("new List<string> { \"a\" }", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyCatchOfExceptionIsFoundWhateverItsVariableAndComments()
    {
        var source = Method("try { } catch (Exception ex) { }\ntry { } catch (Exception e)\n{\n    // nothing to do\n}\ntry { } catch (Exception e) { throw; }\ntry { } catch (InvalidOperationException e) { }");
        Assert.Equal(2, (await MatchedAsync(source, "catch (Exception $e$) { }")).Count);
    }

    [Fact]
    public async Task AsyncVoidMethodsAreFoundWithAnyModifiersParametersAndBody()
    {
        var source = "using System;\nusing System.Threading.Tasks;\nclass C\n{\n    private async void OnClick(object sender, EventArgs e) { await Task.Yield(); }\n    async void Run() { }\n    public async Task Good() { await Task.Yield(); }\n    void Sync() { }\n    [Obsolete] public static async void Old(int a) { }\n}\n";
        var matched = await MatchedAsync(source, "async void $m$($args$) { $body$ }");
        Assert.Equal(3, matched.Count);
        Assert.StartsWith("private async void OnClick", matched[0], StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ matching

    [Fact]
    public async Task ARepeatedPlaceholderMustBindEquivalentCodeBothTimes()
    {
        var matched = await MatchedAsync(Method("var d = a + a;\nvar e = a + b;\nvar f = (a) + a;\nvar g = a.ToString() + a.ToString();"), "$x$ + $x$");
        Assert.Equal(["a + a", "(a) + a", "a.ToString() + a.ToString()"], matched);
    }

    [Fact]
    public async Task TriviaCommentsAndParenthesesAroundExpressionsDoNotMatter()
    {
        var matched = await MatchedAsync(Method("var d = (a) /* left */ ==\n   null;\nvar e = ((a == (null)));"), "$x$ == null");
        Assert.Equal(2, matched.Count);
    }

    [Fact]
    public async Task ThisAndAliasesAreNotNormalised()
    {
        var source = "using L = System.Console;\nclass C\n{\n    int a;\n    void M() { var d = a == 0; var e = this.a == 0; System.Console.WriteLine(); L.WriteLine(); }\n}\n";
        Assert.Equal(["a == 0"], await MatchedAsync(source, "a == 0"));
        Assert.Equal(["System.Console.WriteLine()"], await MatchedAsync(source, "System.Console.WriteLine()"));
    }

    [Fact]
    public async Task AnArgumentsPlaceholderBindsARunInTheMiddleOfTheList()
    {
        var source = Method("Log(a, b, c, 1);\nLog(a, 1);\nLog(a, b);\nLog(1);");
        var placeholders = new StructuralSearchPlaceholder[] { new("rest", StructuralSearchPlaceholderKind.Arguments) };
        var matched = await MatchedAsync(source, "Log($first$, $rest$, 1)", placeholders);
        Assert.Equal(["Log(a, b, c, 1)", "Log(a, 1)"], matched);
        var result = await FindAsync(One(source), "Log($first$, $rest$, 1)", placeholders);
        Assert.Equal("b, c", result.Matches[0].Bindings.Single(binding => binding.Name == "rest").Text);
        Assert.Equal("", result.Matches[1].Bindings.Single(binding => binding.Name == "rest").Text);
    }

    [Fact]
    public async Task AnEmptyArgumentsRunTakesItsCommaWithItWhenReplaced()
    {
        var placeholders = new StructuralSearchPlaceholder[] { new("rest", StructuralSearchPlaceholderKind.Arguments) };
        var (text, _) = await ReplaceAsync(Method("Log(a, b, c);\nLog(a);"), "Log($first$, $rest$)", "Trace($first$, $rest$)", placeholders);
        Assert.Contains("Trace(a, b, c);", text, StringComparison.Ordinal);
        Assert.Contains("Trace(a);", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStatementsPlaceholderBindsARunOfStatements()
    {
        var source = Method("lock (a) { b.ToString(); c.ToString(); }\nlock (b) { }");
        var result = await FindAsync(One(source), "lock ($l$) { $body$ }");
        Assert.Equal(2, result.Total);
        Assert.Equal("b.ToString(); c.ToString();", result.Matches[0].Bindings.Single(binding => binding.Name == "body").Text);
    }

    [Fact]
    public async Task SeveralStatementsMatchConsecutiveStatementsInAnyBlock()
    {
        var source = Method("var x = a.ToString();\nreturn;\n}\nvoid N(object a)\n{\nif (a != null)\n{\n    var y = a.GetHashCode();\n    return;\n}\nvar z = 1;\nz++;");
        var matched = await MatchedAsync(source, "var $v$ = $e$; return;");
        Assert.Equal(2, matched.Count);
        Assert.StartsWith("var y = a.GetHashCode();", matched[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task StatementsAroundARunAreMatchedGreedily()
    {
        var source = Method("a.ToString();\nb.ToString();\nc.ToString();\nreturn;");
        var result = await FindAsync(One(source), "a.ToString(); $rest$ return;");
        Assert.Equal(1, result.Total);
        Assert.Equal("b.ToString(); …", result.Matches[0].Bindings.Single().Text);
    }

    [Fact]
    public async Task AStatementOnItsOwnMatchesABlockHoldingOnlyThatStatement()
    {
        var source = Method("if (a == null) return;\nif (b == null) { return; }\nif (c == null) { c.ToString(); return; }");
        Assert.Equal(2, (await MatchedAsync(source, "if ($x$ == null) return;")).Count);
        Assert.Equal(2, (await MatchedAsync(source, "if ($x$ == null) { return; }")).Count);
    }

    [Fact]
    public async Task NestedMatchesAreAllFound()
    {
        var source = Method("var d = a != null ? a : (b != null ? b : c);");
        Assert.Equal(2, (await MatchedAsync(source, "$x$ != null ? $x$ : $y$")).Count);
    }

    [Fact]
    public async Task OverlappingMatchesAreReplacedOutermostFirstAndTheInnerOnesCounted()
    {
        var (text, result) = await ReplaceAsync(Method("var d = a != null ? a : (b != null ? b : c);"), "$x$ != null ? $x$ : $y$", "$x$ ?? $y$");
        Assert.Contains("var d = a ?? (b != null ? b : c);", text, StringComparison.Ordinal);
        Assert.Equal(1, result.Replaced);
        Assert.Equal(1, result.Nested);
        Assert.Contains(result.Edit!.Warnings, warning => warning.Contains("inside another match", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MemberModifiersInThePatternMustAllBeThereInAnyOrder()
    {
        var source = "class C\n{\n    public static int A() => 1;\n    static public int B() => 1;\n    public int D() => 1;\n}\n";
        Assert.Equal(2, (await MatchedAsync(source, "static int $m$() => 1;")).Count);
        Assert.Equal(3, (await MatchedAsync(source, "int $m$() => 1;")).Count);
    }

    [Fact]
    public async Task AttributesMatterOnlyWhenThePatternHasThem()
    {
        var source = "using System;\nclass C\n{\n    [Obsolete] void A() { }\n    void B() { }\n}\n";
        Assert.Equal(2, (await MatchedAsync(source, "void $m$() { }")).Count);
        Assert.Equal(["[Obsolete] void A() { }"], await MatchedAsync(source, "[Obsolete] void $m$() { }"));
    }

    [Fact]
    public async Task NumericLiteralsAreComparedAsWritten()
    {
        var source = Method("var d = 1L + 0; var e = 1 + 0;");
        Assert.Equal(["1 + 0"], await MatchedAsync(source, "1 + 0"));
    }

    [Fact]
    public async Task VerbatimAndRegularStringsWithTheSameValueMatch()
    {
        Assert.Equal(2, (await MatchedAsync(Method("var d = text == \"a\"; var e = text == @\"a\";"), "text == \"a\"")).Count);
    }

    [Fact]
    public async Task PreprocessorDisabledCodeIsNotSearched()
    {
        var source = Method("#if NEVER\nvar d = a == null;\n#endif\nvar e = b == null;");
        Assert.Equal(["b == null"], await MatchedAsync(source, "$x$ == null"));
    }

    [Fact]
    public async Task AnIdentifierPlaceholderBindsOnlyASimpleName()
    {
        var source = Method("var d = a == null; var e = a.ToString() == null;");
        Assert.Equal(["a == null"], await MatchedAsync(source, "$x$ == null", new StructuralSearchPlaceholder("x", StructuralSearchPlaceholderKind.Identifier)));
    }

    [Fact]
    public async Task ATypePlaceholderBindsAnyType()
    {
        var result = await FindAsync(One(Method("var d = new List<int>(); var e = new List<Dictionary<string, int>>(); var f = new List<int[]>();")), "new List<$T$>()");
        Assert.Equal(["int", "Dictionary<string, int>", "int[]"], result.Matches.Select(match => match.Bindings.Single().Text));
    }

    // ------------------------------------------------------------------ constraints

    [Fact]
    public async Task TheTextRuleMustMatchWhatThePlaceholderBound()
    {
        var source = Method("var d = a == null; var e = b == null; var f = text == null;");
        Assert.Equal(["a == null", "b == null"], await MatchedAsync(source, "$x$ == null", new StructuralSearchPlaceholder("x", StructuralSearchPlaceholderKind.Expression, TextPattern: "^[ab]$")));
    }

    [Fact]
    public async Task TheTextRuleAppliesToRunsToo()
    {
        var source = Method("Console.WriteLine(\"x\");\nConsole.WriteLine(a, b);");
        var matched = await MatchedAsync(source, "Console.WriteLine($args$)", new StructuralSearchPlaceholder("args", StructuralSearchPlaceholderKind.Arguments, TextPattern: ","));
        Assert.Equal(["Console.WriteLine(a, b)"], matched);
    }

    [Fact]
    public async Task TheTextRuleAppliesToIdentifiers()
    {
        var source = "class C\n{\n    void OnLoaded() { }\n    void Save() { }\n}\n";
        Assert.Equal(["void OnLoaded() { }"], await MatchedAsync(source, "void $m$() { }", new StructuralSearchPlaceholder("m", StructuralSearchPlaceholderKind.Identifier, TextPattern: "^On")));
    }

    [Theory]
    [InlineData(StructuralSearchLiteral.Any, 4)]
    [InlineData(StructuralSearchLiteral.LiteralOnly, 3)]
    [InlineData(StructuralSearchLiteral.NotLiteral, 1)]
    public async Task TheLiteralRuleKeepsOrDropsLiterals(StructuralSearchLiteral literal, int count)
    {
        var source = Method("Console.WriteLine(1);\nConsole.WriteLine(\"x\");\nConsole.WriteLine(-2);\nConsole.WriteLine(a);");
        var matched = await MatchedAsync(source, "Console.WriteLine($v$)", new StructuralSearchPlaceholder("v", StructuralSearchPlaceholderKind.Expression, Literal: literal));
        Assert.Equal(count, matched.Count);
    }

    [Theory]
    [InlineData("System.Threading.Tasks.Task", 2)]
    [InlineData("System.Threading.Tasks.Task<T>", 1)]
    [InlineData("System.Collections.Generic.IEnumerable<T>", 2)]
    [InlineData("string", 1)]
    [InlineData("object", 5)]
    [InlineData("System.Nonexistent", 0)]
    public async Task TheTypeRuleAcceptsTheTypeAndWhatDerivesFromIt(string typeName, int count)
    {
        var source = "using System.Collections.Generic;\nusing System.Threading.Tasks;\nclass C\n{\n    void M(Task<int> t, Task u, List<int> l, string s, int i)\n    {\n        Use(t); Use(u); Use(l); Use(s); Use(i);\n    }\n    void Use(object o) { }\n}\n";
        var matched = await MatchedAsync(source, "Use($x$)", new StructuralSearchPlaceholder("x", StructuralSearchPlaceholderKind.Expression, TypeName: typeName));
        Assert.Equal(count, matched.Count);
    }

    [Fact]
    public async Task TheAnalysisSaysWhetherATypeNameResolves()
    {
        var solution = One(Method(""));
        var found = await FindAsync(solution, "$x$.Result", [new("x", StructuralSearchPlaceholderKind.Expression, TypeName: "System.Threading.Tasks.Task")]);
        Assert.True(found.Analysis.Placeholders.Single().TypeResolved);
        Assert.Contains("Task", found.Analysis.Placeholders.Single().TypeStatus, StringComparison.Ordinal);
        var missing = await StructuralSearchRunner.FindAsync(new(1, "$x$.Result", Placeholders: [new("x", StructuralSearchPlaceholderKind.Expression, TypeName: "Tasks.Nope")], AnalyzeOnly: true),
            [], solution.Projects, true, CancellationToken.None);
        Assert.False(missing.Analysis.Placeholders.Single().TypeResolved);
        Assert.Contains("full name", missing.Analysis.Placeholders.Single().TypeStatus, StringComparison.Ordinal);
        Assert.Empty(missing.Matches);
    }

    // ------------------------------------------------------------------ the prefilter

    public static TheoryData<string, string> PrefilterCases => new()
    {
        { "$x$ == null", "class C { bool M(object a) => a == null; }" },
        { "$x$ == null", "class C { bool M(object a) => a != null; }" },
        { "if ($c$) return true; else return false;", "class C { bool M(bool a) { if (a) { return true; } else { return false; } } }" },
        { "$s$.Count() > 0", "using System.Linq; class C { bool M(int[] s) => s.@Count() > 0; }" },
        { "catch (Exception $e$) { }", "using System; class C { void M() { try { } catch (Exception e) { /* c */ } } }" },
        { "async void $m$($args$) { $body$ }", "class C { private async void M() { } }" },
        { "Console.WriteLine($args$)", "class C { void M() { System.Console.WriteLine(); } }" },
        { "new List<$T$>()", "using System.Collections.Generic; class C { object M() => new List<int>(); }" },
        { "$x$ + $x$", "class C { int M(int a) => (a) + a; }" },
        { "Log($first$, $rest$)", "class C { void M() { Log(1, 2, 3); } void Log(params int[] a) { } }" },
    };

    [Theory]
    [MemberData(nameof(PrefilterCases))]
    public async Task ThePrefilterNeverDropsARealMatch(string pattern, string source)
    {
        var solution = Solution(("App", "A.cs", source), ("App", "B.cs", "class Unrelated { }"), ("App", "D.cs", "class D { void M() { \\u0061.ToString(); } }"));
        var with = await FindAsync(solution, pattern, prefilter: true);
        var without = await FindAsync(solution, pattern, prefilter: false);
        Assert.Equal(without.Matches.Select(match => (match.Path, match.Start)), with.Matches.Select(match => (match.Path, match.Start)));
        if (StructuralSearchPattern.Read(pattern, out _)!.RequiredWords.Count != 0) Assert.True(with.FilesSkipped >= 1, "The unrelated file should not have been parsed.");
    }

    [Fact]
    public void ThePrefilterRequiresEveryIdentifierAndKeywordButNoPlaceholder()
    {
        var pattern = StructuralSearchPattern.Read("if ($c$) return true; else return false;", out _)!;
        Assert.Equal(["if", "return", "true", "else", "false"], pattern.RequiredWords);
        var (_, query) = StructuralSearchQuery.Read(new(1, "$s$.Count() > 0"));
        Assert.True(query!.MayMatch("x.Count() > 0"));
        Assert.False(query.MayMatch("x.Length > 0"));
        Assert.True(query.MayMatch("x.\\u0043ount() > 0"));
    }

    // ------------------------------------------------------------------ scope, generated code, limits and cancellation

    [Fact]
    public async Task TheScopeIsTheFileTheProjectOrEveryProject()
    {
        var solution = Solution(("App", "A.cs", "class A { bool M(object a) => a == null; }"), ("App", "B.cs", "class B { bool M(object a) => a == null; }"),
            ("Lib", "C.cs", "class C { bool M(object a) => a == null; }"));
        Assert.Equal(1, (await FindAsync(solution, "$x$ == null", path: PathOf("App", "A.cs"))).Total);
        Assert.Equal(2, (await FindAsync(solution, "$x$ == null", project: PathOf("App", "App.csproj"))).Total);
        var all = await FindAsync(solution, "$x$ == null");
        Assert.Equal(3, all.Total);
        Assert.Equal(["App", "App", "Lib"], all.Matches.Select(match => match.ProjectName));
    }

    [Theory]
    [InlineData("View.g.cs", "class V { bool M(object a) => a == null; }")]
    [InlineData("View.g.i.cs", "class V { bool M(object a) => a == null; }")]
    [InlineData("Form.Designer.cs", "class V { bool M(object a) => a == null; }")]
    [InlineData("Header.cs", "// <auto-generated/>\nclass V { bool M(object a) => a == null; }")]
    public async Task GeneratedFilesAreLeftOut(string file, string text)
    {
        var solution = Solution(("App", "A.cs", "class A { bool M(object a) => a == null; }"), ("App", file, text));
        var result = await FindAsync(solution, "$x$ == null");
        Assert.Equal(1, result.Total);
        Assert.EndsWith("A.cs", result.Matches.Single().Path, StringComparison.Ordinal);
        var (_, replaced) = await ReplaceAsync("", "$x$ == null", "$x$ is null", solution: solution);
        Assert.Equal(1, replaced.Replaced);
    }

    [Fact]
    public async Task OnlyTheFirstMatchesUpToTheLimitAreListedButAllAreCounted()
    {
        var body = string.Join("\n", Enumerable.Range(0, 30).Select(index => $"var v{index} = a == null;"));
        var result = await FindAsync(One(Method(body)), "$x$ == null", limit: 10);
        Assert.Equal(30, result.Total);
        Assert.Equal(10, result.Matches.Count);
        Assert.True(result.Truncated);
    }

    [Fact]
    public async Task ASearchCanBeCancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FindAsync(One(Method("var d = a == null;")), "$x$ == null", token: cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StructuralSearchRunner.ReplaceAsync(new(new(1, "$x$ == null", "$x$ is null")),
            StructuralSearchRunner.Documents(One(Method("var d = a == null;")), null, null), _ => 0, cancel.Token));
    }

    [Fact]
    public async Task MatchesCarryLinesColumnsShortTextAndBindings()
    {
        var source = "class C\n{\n    bool M(object a) =>\n        a.ToString()\n            .Trim() == null;\n}\n";
        var result = await FindAsync(One(source), "$x$ == null");
        var match = result.Matches.Single();
        Assert.Equal((4, 9), (match.Line, match.Column));
        Assert.Equal("a.ToString() …", match.Text);
        Assert.Equal("x", match.Bindings.Single().Name);
        Assert.Equal(StructuralSearchQuery.Hash(source), match.FileHash);
    }

    [Fact]
    public async Task KeysTellApartMatchesWithTheSameText()
    {
        var result = await FindAsync(One(Method("var d = a == null; var e = a == null; var f = b == null;")), "$x$ == null");
        Assert.Equal(3, result.Matches.Select(match => match.Key).Distinct().Count());
        Assert.StartsWith("1:", result.Matches[1].Key, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ replacing

    [Fact]
    public async Task LeadingAndTrailingCommentsOfAMatchAreKept()
    {
        var (text, _) = await ReplaceAsync(Method("var d = /* before */ a == null /* after */;\n// above\nif (b == null) { } // beside"), "$x$ == null", "$x$ is null");
        Assert.Contains("var d = /* before */ a is null /* after */;", text, StringComparison.Ordinal);
        Assert.Contains("// above\n        if (b is null) { } // beside", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommentsInsideBoundCodeAreKept()
    {
        var (text, _) = await ReplaceAsync(Method("var d = a.ToString(/* why */) == null;"), "$x$ == null", "$x$ is null");
        Assert.Contains("a.ToString(/* why */) is null", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("var d = a.Equals(b);", "$x$.Equals($y$)", "$x$ == $y$", "var d = a == b;")]
    [InlineData("var d = !a.Equals(b);", "$x$.Equals($y$)", "$x$ == $y$", "var d = !(a == b);")]
    [InlineData("var d = Twice(1 + 2);", "Twice($x$)", "$x$ * 2", "var d = (1 + 2) * 2;")]
    [InlineData("var d = Twice(1 * 2);", "Twice($x$)", "$x$ * 2", "var d = 1 * 2 * 2;")]
    [InlineData("var d = Twice(1 * 2);", "Twice($x$)", "2 * $x$", "var d = 2 * (1 * 2);")]
    [InlineData("var d = Twice(b ?? c);", "Twice($x$)", "$x$.ToString()", "var d = (b ?? c).ToString();")]
    [InlineData("var d = Twice(b.c);", "Twice($x$)", "$x$.ToString()", "var d = b.c.ToString();")]
    [InlineData("var d = Twice(a ? 1 : 2);", "Twice($x$)", "-$x$", "var d = -(a ? 1 : 2);")]
    [InlineData("var d = Twice(a ? 1 : 2);", "Twice($x$)", "Use($x$)", "var d = Use(a ? 1 : 2);")]
    [InlineData("var d = Twice(b ?? c);", "Twice($x$)", "$x$ ?? 0", "var d = (b ?? c) ?? 0;")]
    [InlineData("var d = Twice(b ?? c);", "Twice($x$)", "0 ?? $x$", "var d = 0 ?? b ?? c;")]
    [InlineData("var d = Twice(x => x);", "Twice($x$)", "$x$", "var d = x => x;")]
    [InlineData("var d = $\"{Twice(a ? 1 : 2)}\";", "Twice($x$)", "$x$", "var d = $\"{(a ? 1 : 2)}\";")]
    public async Task ParenthesesAreAddedOnlyWhereTheyAreNeeded(string statement, string pattern, string replacement, string expected)
    {
        var (text, result) = await ReplaceAsync("class C\n{\n    void M(dynamic a, dynamic b, dynamic c)\n    {\n        " + statement + "\n    }\n}\n", pattern, replacement);
        Assert.Equal(1, result.Replaced);
        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheResultIsFormattedWithTheFilesRules()
    {
        var source = Method("if (a)\n    return true;\nelse\n    return false;");
        var (text, _) = await ReplaceAsync(source, "if ($c$) return true; else return false;", "if (!$c$)\n{\nreturn false;\n}\nreturn true;");
        Assert.Contains("        if (!a)\n        {\n            return false;\n        }\n        return true;", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public async Task TheReplacementUsesTheFilesLineEndingsWhateverTheMachine(string newLine)
    {
        var source = Method("if (a)\n    return true;\nelse\n    return false;").ReplaceLineEndings(newLine);
        // The replacement is written with the other line ending, as a box on another machine might give it.
        var other = newLine == "\n" ? "\r\n" : "\n";
        var (text, result) = await ReplaceAsync(source, "if ($c$) return true; else return false;", "if (!$c$)\n{\nreturn false;\n}\nreturn true;".ReplaceLineEndings(other));
        Assert.Equal(1, result.Replaced);
        int crlf = text.Split("\r\n").Length - 1, lf = text.Count(character => character == '\n') - crlf, cr = text.Count(character => character == '\r') - crlf;
        Assert.Equal(0, cr);
        if (newLine == "\r\n") Assert.Equal(0, lf);
        else Assert.Equal(0, crlf);
        Assert.Contains("        if (!a)\n        {\n            return false;\n        }\n        return true;", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        // A line break the formatter itself adds, before the brace of a block it puts under the if, is the file's too.
        var (block, _) = await ReplaceAsync(Method("if (a != null) Save();").ReplaceLineEndings(newLine), "Save();", "Save(); Audit();");
        Assert.Contains("if (a != null)\n        {\n            Save(); Audit();\n        }", block.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        int blockCrlf = block.Split("\r\n").Length - 1;
        Assert.Equal(newLine == "\r\n" ? block.Count(character => character == '\n') : 0, blockCrlf);
        Assert.Equal(blockCrlf, block.Count(character => character == '\r'));
    }

    [Fact]
    public async Task AStatementsRunIsMovedWithItsSemicolons()
    {
        var source = Method("lock (a) { b.ToString(); c.ToString(); }");
        var (text, _) = await ReplaceAsync(source, "lock ($l$) { $body$ }", "using (Guard($l$)) { $body$; }");
        Assert.Contains("using (Guard(a)) { b.ToString(); c.ToString(); }", text, StringComparison.Ordinal);
        Assert.DoesNotContain(";;", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMemberIsRewrittenWithItsBody()
    {
        var source = "using System.Threading.Tasks;\nclass C\n{\n    async void Run(int a) { await Task.Yield(); }\n}\n";
        var (text, _) = await ReplaceAsync(source, "async void $m$($args$) { $body$ }", "async Task $m$($args$) { $body$ }");
        Assert.Contains("async Task Run(int a) { await Task.Yield(); }", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACatchClauseIsRewritten()
    {
        var (text, _) = await ReplaceAsync(Method("try { } catch (Exception e) { }"), "catch (Exception $e$) { }", "catch (Exception $e$) { Log($e$); }");
        Assert.Contains("catch (Exception e) { Log(e); }", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARewriteThatWouldNotBeValidIsCountedAndLeftOut()
    {
        var (text, result) = await ReplaceAsync(Method("lock (a) { b.ToString(); }"), "lock ($l$) { $body$ }", "Use($body$);");
        Assert.Equal(0, result.Replaced);
        Assert.Equal(1, result.Failed);
        Assert.Contains("lock (a)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyTheChosenMatchesAreReplaced()
    {
        var source = Method("var d = a == null; var e = b == null; var f = c == null;");
        var solution = One(source);
        var found = await FindAsync(solution, "$x$ == null");
        var target = new StructuralSearchTarget(found.Matches[1].Path, found.Matches[1].FileHash, [found.Matches[1].Key]);
        var (text, result) = await ReplaceAsync(source, "$x$ == null", "$x$ is null", targets: [target], solution: solution);
        Assert.Equal(1, result.Replaced);
        Assert.Contains("var d = a == null; var e = b is null; var f = c == null;", text, StringComparison.Ordinal);
        Assert.Equal(0, result.Changed);
    }

    [Fact]
    public async Task ChosenMatchesInAFileChangedSinceTheSearchAreLeftOutNotGuessed()
    {
        var source = Method("var d = a == null; var e = b == null;");
        var before = One(source);
        var found = await FindAsync(before, "$x$ == null");
        var chosen = found.Matches[1];
        // Code is added above the matches after the search: the file is not what the choice was made in.
        var edited = "// added\n" + source.Replace("var d", "var q = 1; var d", StringComparison.Ordinal);
        var (text, result) = await ReplaceAsync(edited, "$x$ == null", "$x$ is null", targets: [new(chosen.Path, chosen.FileHash, [chosen.Key])], solution: One(edited));
        Assert.Equal(1, result.Changed);
        Assert.Equal(0, result.Replaced);
        Assert.Equal(1, result.Missing);
        Assert.Equal(edited, text);
        Assert.Contains(result.Edit!.Warnings, warning => warning.Contains("search again", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AChosenMatchIsNeverTakenOverByAnIdenticalOneAfterAnEdit()
    {
        var source = Method("var d = a == null;\nvar e = a == null;");
        var found = await FindAsync(One(source), "$x$ == null");
        var first = found.Matches[0];
        // The chosen first one is deleted; the second has the same text, and would now be the first of its kind.
        var edited = source.Replace("var d = a == null;\n", "", StringComparison.Ordinal);
        var (text, result) = await ReplaceAsync(edited, "$x$ == null", "$x$ is null", targets: [new(first.Path, first.FileHash, [first.Key])], solution: One(edited));
        Assert.Equal(0, result.Replaced);
        Assert.Equal(1, result.Missing);
        Assert.Contains("var e = a == null;", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReplaceAllStillSearchesAChangedFileAgain()
    {
        var source = Method("var d = a == null; var e = b == null;");
        var found = await FindAsync(One(source), "$x$ == null");
        var edited = "// added\n" + source;
        var (text, result) = await ReplaceAsync(edited, "$x$ == null", "$x$ is null", targets: [new(found.Matches[0].Path, found.Matches[0].FileHash, null)], solution: One(edited));
        Assert.Equal(1, result.Changed);
        Assert.Equal(2, result.Replaced);
        Assert.Contains("var d = a is null; var e = b is null;", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CodeThatLooksLikeAPlaceholderIsCopiedAsItIs()
    {
        var call = await ReplaceAsync(Method("Use(\"$price$\", a);"), "Use($args$)", "Log($args$)");
        Assert.Contains("Log(\"$price$\", a);", call.Text, StringComparison.Ordinal);
        var expression = await ReplaceAsync(Method("var d = \"$x$\" + text == null; // $x$"), "$x$ == null", "$x$ is null");
        Assert.Contains("var d = \"$x$\" + text is null; // $x$", expression.Text, StringComparison.Ordinal);
        var statements = await ReplaceAsync(Method("Save(\"$y$\");"), "Save($v$);", "Save($v$); Audit($v$);");
        Assert.Contains("Audit(\"$y$\");", statements.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("if (a != null) Save();", "if (a != null)\n        {\n            Save(); Audit();\n        }")]
    [InlineData("if (a != null) { Save(); }", "if (a != null) { Save(); Audit(); }")]
    [InlineData("if (a != null) Load(); else Save();", "else\n        {\n            Save(); Audit();\n        }")]
    [InlineData("foreach (var item in s) Save();", "foreach (var item in s)\n        {\n            Save(); Audit();\n        }")]
    [InlineData("while (a != null) Save();", "while (a != null)\n        {\n            Save(); Audit();\n        }")]
    [InlineData("done: Save();", "done: Save(); Audit();")]
    [InlineData("Load(); Save();", "Load(); Save(); Audit();")]
    public async Task SeveralStatementsReplacingTheBodyOfAnIfOrLoopStayItsBody(string body, string expected)
    {
        var (text, result) = await ReplaceAsync(Method(body), "Save();", "Save(); Audit();");
        Assert.Equal(1, result.Replaced);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.DoesNotContain(CSharpSyntaxTree.ParseText(text).GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task ADeclarationReplacingTheBodyOfAnIfGetsABlock()
    {
        var (text, _) = await ReplaceAsync(Method("if (a != null) Save();"), "Save();", "var saved = Save();");
        Assert.DoesNotContain(CSharpSyntaxTree.ParseText(text).GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Contains("{\n            var saved = Save();\n        }", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("var d = Negate(-a);", "Negate($x$)", "-$x$", "var d = -(-a);")]
    [InlineData("var d = Negate(--a);", "Negate($x$)", "-$x$", "var d = -(--a);")]
    [InlineData("var d = Plus(+a);", "Plus($x$)", "+$x$", "var d = +(+a);")]
    [InlineData("var d = Not(!a);", "Not($x$)", "!$x$", "var d = !!a;")]
    [InlineData("var d = Negate(~a);", "Negate($x$)", "-$x$", "var d = -~a;")]
    [InlineData("var d = Sub(a, -b);", "Sub($x$, $y$)", "$x$-$y$", "var d = a - (-b);")]
    [InlineData("var d = Add(a, +b);", "Add($x$, $y$)", "$x$+$y$", "var d = a + (+b);")]
    [InlineData("var d = Sub(a, -b);", "Sub($x$, $y$)", "$x$ - $y$", "var d = a - -b;")]
    [InlineData("var d = a-Negate(b);", "Negate($x$)", "-$x$", "var d = a-(-b);")]
    [InlineData("var d = a+Plus(b);", "Plus($x$)", "+$x$", "var d = a+(+b);")]
    [InlineData("var d = a-Negate(b);", "Negate($x$)", "0 - $x$", "var d = a-(0 - b);")]
    public async Task OperatorsThatWouldRunTogetherKeepTheirBrackets(string body, string pattern, string replacement, string expected)
    {
        var (text, result) = await ReplaceAsync(Method(body), pattern, replacement);
        Assert.Equal(1, result.Replaced);
        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddressAndIndirectionThatWouldRunTogetherKeepTheirBrackets()
    {
        var source = "unsafe class C\n{\n    void M(int x, int** p)\n    {\n        var q = Address(&x);\n        var r = Deref(*p);\n    }\n}\n";
        var (address, _) = await ReplaceAsync(source, "Address($x$)", "&$x$");
        Assert.Contains("var q = &(&x);", address, StringComparison.Ordinal);
        var (deref, _) = await ReplaceAsync(source, "Deref($x$)", "*$x$");
        Assert.Contains("var r = **p;", deref, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChosenMatchThatIsGoneIsCounted()
    {
        var source = Method("var d = a == null;");
        var found = await FindAsync(One(source), "$x$ == null");
        var chosen = found.Matches.Single();
        var (_, result) = await ReplaceAsync("", "$x$ == null", "$x$ is null", targets: [new(chosen.Path, chosen.FileHash, [chosen.Key])],
            solution: One(Method("var d = a is null;")));
        Assert.Equal(0, result.Replaced);
        Assert.Equal(1, result.Missing);
        Assert.Equal(1, result.Changed);
    }

    [Fact]
    public async Task EditsCarryTheHashOfTheTextTheyWereComputedFrom()
    {
        var source = Method("var d = a == null;");
        var (_, result) = await ReplaceAsync(source, "$x$ == null", "$x$ is null");
        Assert.Equal(StructuralSearchQuery.Hash(source), result.Edit!.Documents.Single().ExpectedTextHash);
    }

    [Fact]
    public async Task ReplacingWithoutAReplacementIsRefused()
    {
        var result = await StructuralSearchRunner.ReplaceAsync(new(new(1, "$x$ == null")), StructuralSearchRunner.Documents(One(Method("")), null, null), _ => 0, CancellationToken.None);
        Assert.Null(result.Edit);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task EveryExampleOfTheOverlayReadsAndItsReplacementParses()
    {
        (string Pattern, string? Replacement)[] examples =
        [
            ("$x$ == null", "$x$ is null"), ("$x$ != null ? $x$ : $y$", "$x$ ?? $y$"), ("if ($c$) return true; else return false;", "return $c$;"),
            ("$s$.Count() > 0", "$s$.Any()"), ("string.Format($args$)", null), ("Console.WriteLine($args$)", null), ("$x$.Result", null),
            ("new List<$T$>()", "[]"), ("catch (Exception $e$) { }", null), ("async void $m$($args$) { $body$ }", null)
        ];
        foreach (var (pattern, replacement) in examples)
        {
            var (analysis, query) = StructuralSearchQuery.Read(new(1, pattern, replacement));
            Assert.True(query is not null, $"{pattern}: {analysis.PatternError} {analysis.ReplacementError}");
            await Task.CompletedTask;
        }
    }
}
