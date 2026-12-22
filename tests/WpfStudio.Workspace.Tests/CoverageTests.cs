using System.Text;
using System.Xml;
using WpfStudio.Workspace.Coverage;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests.Coverage;

public sealed class CoverageTests
{
    private const string Calc = @"C:\src\Shop\Lib\Calc.cs";
    private const string CalcMore = @"C:\src\Shop\Lib\Calc.More.cs";
    private const string CalcTests = @"C:\src\Shop\Lib.Tests\CalcTests.cs";
    private static readonly string[] Workspace = [Calc, CalcMore, CalcTests];
    private static readonly DateTimeOffset RanAt = new(2026, 12, 17, 9, 30, 0, TimeSpan.Zero);

    private static CoberturaReport Read(string xml) => CoberturaReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
    private static CoveragePathMapper Mapper(params string[] files) => new(files.Length == 0 ? Workspace : files, _ => false);
    private static CoverageResult Merge(params string[] xml) => CoverageMerger.Merge(xml.Select(Read), Mapper(), "test", RanAt, _ => null);

    private static CoverageType Type(CoverageResult result, string assembly, string fullName) =>
        Assert.Single(Assert.Single(result.Assemblies, each => each.Name == assembly).Types, type => type.FullName == fullName);

    private static string Report(string body, string sources = "") =>
        $"<?xml version=\"1.0\"?><coverage><sources>{sources}</sources><packages><package name=\"Lib\"><classes>{body}</classes></package></packages></coverage>";

    // ------------------------------------------------------------------ Reading both dialects

    [Fact]
    public void CoverletsReportIsReadWithItsTypesMethodsAndBranches()
    {
        var result = Merge(CoverageSamples.Coverlet);

        // The totals the report states for itself.
        Assert.Equal(new CoverageCounts(21, 23, 7, 10), result.Counts);
        var lib = Assert.Single(result.Assemblies);
        Assert.Equal("Lib", lib.Name);
        Assert.Equal(["Shop.Box<>", "Shop.Calc", "Shop.Calc.Inner"], lib.Types.Select(type => type.FullName));

        // A partial class in two files, with its async method, iterator and local function under the methods they are written in.
        var calc = Type(result, "Lib", "Shop.Calc");
        Assert.Equal([Calc, CalcMore], calc.Parts.Select(part => part.Path));
        Assert.Equal(new CoverageCounts(17, 19, 5, 8), calc.Counts);
        Assert.Equal(["Add", "Sign", "TwiceAsync", "Upto", "Never", "Neg"], calc.Methods.Select(method => method.Name));
        Assert.Equal([15, 16, 17, 18], calc.Methods.Single(method => method.Name == "TwiceAsync").Lines.Select(line => line.Number));
        var neg = calc.Methods.Single(method => method.Name == "Neg");
        Assert.Equal((CalcMore, "(System.Int32)"), (neg.Path, neg.Signature));
        Assert.Equal([6, 7, 8, 9], neg.Lines.Select(line => line.Number));

        var file = result.For(Calc)!;
        Assert.True(file.IsLocal);
        Assert.Equal((LineCoverage.Covered, LineCoverage.Partial, LineCoverage.NotCovered, LineCoverage.None), (file.StateOf(5), file.StateOf(9), file.StateOf(11), file.StateOf(1)));
        Assert.Equal(new CoverageLine(22, 6, 2, 2), file.LineAt(22));
        Assert.Equal(LineCoverage.None, file.StateOf(10_000));
    }

    [Fact]
    public void TheMicrosoftCollectorsReportIsReadTheSameWay()
    {
        var result = Merge(CoverageSamples.Microsoft);

        // Its own totals say 30 of 32: it counts a line twice when a lambda on it has a class of its own. Here each line counts once.
        Assert.Equal(new CoverageCounts(28, 30, 7, 10), result.Counts);
        Assert.Equal(["Lib", "Lib.Tests"], result.Assemblies.Select(assembly => assembly.Name));
        // It nests with a dot and writes a lambda's class of a generic type as Box.<>c<T>; both end up where coverlet's would.
        var lib = result.Assemblies[0];
        Assert.Equal(["Shop.Box<T>", "Shop.Calc", "Shop.Calc.Inner"], lib.Types.Select(type => type.FullName));
        Assert.Equal(("Shop", "Calc.Inner"), (lib.Types[2].Namespace, lib.Types[2].Name));
        Assert.Equal(new CoverageCounts(21, 23, 5, 8), lib.Counts);
        Assert.Equal(["Add", "Sign", "TwiceAsync", "Upto", "Never", "Neg"], Type(result, "Lib", "Shop.Calc").Methods.Select(method => method.Name));
        Assert.Equal([".ctor", "Get", "Apply"], Type(result, "Lib", "Shop.Box<T>").Methods.Select(method => method.Name));
        // The test's lambda and async test belong to the tests they are in.
        Assert.Equal(["Adds", "Signs", "Twice", "Upto", "Inner", "Boxes", "Negates"], Type(result, "Lib.Tests", "CalcTests").Methods.Select(method => method.Name));
    }

    [Fact]
    public void ReportsOfTheSameLibraryAreMergedLineByLine()
    {
        // Each test project measures the library it uses. Branches that only one report knows of are still counted.
        var result = Merge(CoverageSamples.Coverlet, CoverageSamples.Microsoft);
        var lib = result.Assemblies.Single(assembly => assembly.Name == "Lib");
        Assert.Equal(new CoverageCounts(21, 23, 7, 10), lib.Counts);
        Assert.Equal(new CoverageLine(16, 1, 2, 2), result.For(Calc)!.LineAt(16));
        Assert.Equal(["Shop.Box<T>", "Shop.Calc", "Shop.Calc.Inner"], lib.Types.Select(type => type.FullName));

        // A line one run missed and another ran is covered; two reports that each saw one of two branches do not make two of two.
        var missed = Report("""<class name="A" filename="C:\src\Shop\Lib\Calc.cs"><lines><line number="3" hits="0" branch="True" condition-coverage="50% (1/2)" /><line number="4" hits="0" /></lines></class>""");
        var ran = Report("""<class name="A" filename="C:\src\Shop\Lib\Calc.cs"><lines><line number="3" hits="2" branch="True" condition-coverage="50% (1/2)" /></lines></class>""");
        var merged = Merge(missed, ran).For(Calc)!;
        Assert.Equal(new CoverageLine[] { new(3, 2, 1, 2), new(4, 0) }, merged.Lines);
        Assert.Equal(LineCoverage.Partial, merged.StateOf(3));
    }

    [Fact]
    public void TheReaderPassesOverWhatItDoesNotKnow()
    {
        var report = Read("""
            <?xml version="1.0"?>
            <!-- written by hand -->
            <coverage><sources><source> C:\a\ </source><source>/b/</source><source /></sources><extra><x /></extra>
              <packages><package name="P"><unknown /><classes>
                <class name="Empty" filename="e.cs" />
                <class name="T" filename="t.cs"><methods><method name="M"><lines><line number="1" hits="x" /><line hits="1" /><line number="2" hits="99999999999" branch="true" condition-coverage="weird" /></lines></method></methods>
                  <lines><line number="5" hits="1" branch="True" condition-coverage="33.33% (1/3)"><conditions><condition number="0" type="jump" coverage="33%" /></conditions></line></lines></class>
              </classes></package></packages></coverage>
            """);
        Assert.Equal([@"C:\a\", "/b/"], report.Sources);
        Assert.Equal(["Empty", "T"], report.Classes.Select(type => type.Name));
        var type = report.Classes[1];
        Assert.Equal(new CoverageLine[] { new(1, 0), new(2, int.MaxValue) }, type.Methods.Single().Lines);
        Assert.Equal(new[] { new CoverageLine(5, 1, 1, 3) }, type.Lines);
    }

    [Fact]
    public void ALargeReportIsReadAsItStreams()
    {
        var xml = new StringBuilder("<coverage><packages><package name=\"P\"><classes>");
        for (int type = 0; type < 200; type++)
        {
            xml.Append(System.Globalization.CultureInfo.InvariantCulture, $"<class name=\"N.T{type}\" filename=\"/src/T{type}.cs\"><methods /><lines>");
            for (int line = 1; line <= 1000; line++) xml.Append(System.Globalization.CultureInfo.InvariantCulture, $"<line number=\"{line}\" hits=\"{line % 2}\" branch=\"False\" />");
            xml.Append("</lines></class>");
        }
        xml.Append("</classes></package></packages></coverage>");
        var result = CoverageMerger.Merge([Read(xml.ToString())], Mapper("/src/none.cs"), "test", RanAt, _ => null);
        Assert.Equal(new CoverageCounts(100_000, 200_000, 0, 0), result.Counts);
        Assert.Equal(200, result.Files.Count);
    }

    [Fact]
    public void GenericTypesOfOneNameStayApartInBothDialects()
    {
        static string Line(int number, int hits) => $"""<lines><line number="{number}" hits="{hits}" /></lines>""";
        var coverlet = Merge(Report($"""
            <class name="Shop.Box" filename="C:\src\Shop\Lib\Calc.cs">{Line(1, 1)}</class>
            <class name="Shop.Box`1" filename="C:\src\Shop\Lib\Calc.cs">{Line(2, 0)}</class>
            <class name="Shop.Box`2" filename="C:\src\Shop\Lib\Calc.cs">{Line(3, 1)}</class>
            <class name="Shop.Box`1/&lt;&gt;c" filename="C:\src\Shop\Lib\Calc.cs">{Line(4, 0)}</class>
            """));
        Assert.Equal(["Shop.Box", "Shop.Box<,>", "Shop.Box<>"], coverlet.Assemblies.Single().Types.Select(type => type.FullName));
        Assert.Equal(new CoverageCounts(0, 2, 0, 0), Type(coverlet, "Lib", "Shop.Box<>").Counts);

        // The Microsoft collector writes the outer type of a lambda's class without its parameters, which the class carries instead.
        var microsoft = Merge(Report($"""
            <class name="Shop.Box.&lt;&gt;c&lt;T&gt;" filename="C:\src\Shop\Lib\Calc.cs">{Line(4, 0)}</class>
            <class name="Shop.Box" filename="C:\src\Shop\Lib\Calc.cs">{Line(1, 1)}</class>
            <class name="Shop.Box&lt;T&gt;" filename="C:\src\Shop\Lib\Calc.cs">{Line(2, 0)}</class>
            <class name="Shop.Box&lt;T1, T2&gt;" filename="C:\src\Shop\Lib\Calc.cs">{Line(3, 1)}</class>
            """));
        Assert.Equal(["Shop.Box", "Shop.Box<T1, T2>", "Shop.Box<T>"], microsoft.Assemblies.Single().Types.Select(type => type.FullName));
        Assert.Equal(new CoverageCounts(0, 2, 0, 0), Type(microsoft, "Lib", "Shop.Box<T>").Counts);
        Assert.Equal(new CoverageCounts(1, 1, 0, 0), Type(microsoft, "Lib", "Shop.Box").Counts);
    }

    [Theory]
    [InlineData("/")]
    [InlineData(".")]
    public void OverloadsWhoseBodiesTheCompilerMovedKeepTheirOwnLines(string nesting)
    {
        string Class(string name, string method, int first, int count, int hits)
        {
            var lines = string.Concat(Enumerable.Range(first, count).Select(line => $"""<line number="{line}" hits="{hits}" />"""));
            return $"""<class name="Shop.Calc{nesting}{name}" filename="C:\src\Shop\Lib\Calc.cs"><methods><method name="{method}" signature="()"><lines>{lines}</lines></method></methods></class>""";
        }
        var body = Class("&lt;RunAsync&gt;d__1", "MoveNext", 10, 2, 1) + Class("&lt;RunAsync&gt;d__2", "MoveNext", 20, 2, 0) + Class("&lt;Upto&gt;d__4", "MoveNext", 30, 2, 1)
            // A lambda in the second overload, and an ordinary overload of Upto before the iterator.
            + Class("&lt;&gt;c", "&lt;RunAsync&gt;b__2_0", 22, 1, 0)
            + """<class name="Shop.Calc" filename="C:\src\Shop\Lib\Calc.cs"><methods><method name="Upto" signature="()"><lines><line number="5" hits="1" /></lines></method></methods></class>""";
        var methods = Type(Merge(Report(body)), "Lib", "Shop.Calc").Methods;
        Assert.Equal(["Upto", "RunAsync", "RunAsync", "Upto"], methods.Select(method => method.Name));
        Assert.Equal([5, 10, 20, 30], methods.Select(method => method.FirstLine));
        Assert.Equal(new CoverageCounts(2, 2, 0, 0), methods[1].Counts);
        Assert.Equal(new CoverageCounts(0, 3, 0, 0), methods[2].Counts);
        Assert.Equal(new CoverageCounts(1, 1, 0, 0), methods[0].Counts);
    }

    // ------------------------------------------------------------------ Names

    [Theory]
    [InlineData("Shop.Calc", "Shop", "Calc", "Shop.Calc", null, null)]
    [InlineData("Shop.Calc/Inner", "Shop", "Calc.Inner", "Shop.Calc.Inner", null, null)]
    [InlineData("Shop.Calc+Inner", "Shop", "Calc.Inner", "Shop.Calc.Inner", null, null)]
    [InlineData("Shop.Calc/<TwiceAsync>d__2", "Shop", "Calc", "Shop.Calc", "TwiceAsync", null)]
    [InlineData("Shop.Calc.<Upto>d__3", "Shop", "Calc", "Shop.Calc", "Upto", null)]
    [InlineData("Shop.Box`2", "Shop", "Box<,>", "Shop.Box`2", null, null)]
    [InlineData("Shop.Box<System.String>", "Shop", "Box<System.String>", "Shop.Box`1", null, null)]
    [InlineData("Shop.Box<System.Collections.Generic.Dictionary<System.String, System.Int32>, T>", "Shop", "Box<System.Collections.Generic.Dictionary<System.String, System.Int32>, T>", "Shop.Box`2", null, null)]
    [InlineData("Shop.Box.<>c<T>", "Shop", "Box", "Shop.Box", "", 1)]
    [InlineData("Shop.Box`1/<>c", "Shop", "Box<>", "Shop.Box`1", "", null)]
    [InlineData("Shop.Box<T>.<Run>d__1", "Shop", "Box<T>", "Shop.Box`1", "Run", null)]
    [InlineData("Shop.Calc/<>c__DisplayClass4_0", "Shop", "Calc", "Shop.Calc", "", null)]
    [InlineData("Program", "", "Program", "Program", null, null)]
    public void ATypeIsNamedAsItIsWritten(string reported, string ns, string name, string key, string? generatedFor, int? outerArityAtMost) =>
        Assert.Equal(new CoverageNames.TypeName(ns, name, key, generatedFor, outerArityAtMost), CoverageNames.ParseType(reported));

    [Theory]
    [InlineData("Add", null, "Add", false)]
    [InlineData("<Run>b__2_0", "", "Run", true)]
    [InlineData("<Neg>g__Local|6_0", null, "Neg", true)]
    [InlineData("MoveNext", "TwiceAsync", "TwiceAsync", true)]
    [InlineData(".cctor", "", ".cctor", true)]
    public void AMethodTheCompilerMadeBelongsToTheMethodItIsWrittenIn(string reported, string? generatedFor, string name, bool isGenerated) =>
        Assert.Equal((name, isGenerated), CoverageNames.ParseMethod(reported, generatedFor));

    // ------------------------------------------------------------------ Paths

    [Fact]
    public void APathThatIsNotHereIsMappedByItsEnd()
    {
        var mapper = new CoveragePathMapper([@"C:\repo\src\Lib\Calc.cs", @"C:\repo\src\Other\Calc.cs", @"C:\repo\src\Lib\Box.cs", @"C:\repo\a\Same.cs", @"C:\repo\b\Same.cs"], _ => false);
        // Deterministic builds, and source links from another machine.
        Assert.Equal<(string, bool)?>((@"C:\repo\src\Lib\Calc.cs", true), mapper.Map([], "/_/src/Lib/Calc.cs"));
        Assert.Equal<(string, bool)?>((@"C:\repo\src\Lib\Box.cs", true), mapper.Map([], @"D:\agent\_work\1\s\src\Lib\Box.cs"));
        // Relative to a source, in either style of path, and found as it is.
        Assert.Equal<(string, bool)?>((@"C:\repo\src\Lib\Calc.cs", true), mapper.Map([@"C:\repo\src\"], @"Lib\Calc.cs"));
        Assert.Equal<(string, bool)?>((@"C:\repo\src\Lib\Calc.cs", true), mapper.Map([@"c:\REPO\src\Lib"], "Calc.cs"));
        // Two that match as well as each other: neither is guessed.
        Assert.Equal<(string, bool)?>(("/_/x/Same.cs", false), mapper.Map([], "/_/x/Same.cs"));
        Assert.Equal<(string, bool)?>(("/elsewhere/Gone.cs", false), mapper.Map([], "/elsewhere/Gone.cs"));
        Assert.Null(mapper.Map([], ""));
    }

    [Fact]
    public void AFileOnDiskIsTakenAsItIs()
    {
        var file = Path.Combine(Path.GetTempPath(), "WpfStudio-Coverage-" + Guid.NewGuid().ToString("N") + ".cs");
        File.WriteAllText(file, "class A { }");
        try
        {
            Assert.Equal<(string, bool)?>((file, true), new CoveragePathMapper([]).Map([], file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData(@"C:\repo\src\App\obj\Debug\net10.0\MainWindow.g.cs", true)]
    [InlineData(@"C:\repo\src\App\obj\Debug\net10.0\Anything.cs", true)]
    [InlineData("/_/src/App/MainWindow.g.i.cs", true)]
    [InlineData(@"C:\repo\src\App\Properties\Resources.Designer.cs", true)]
    [InlineData(@"C:\repo\src\App\Lib.AssemblyInfo.cs", true)]
    [InlineData(@"C:\repo\src\App\MainWindow.xaml.cs", false)]
    [InlineData(@"C:\repo\src\objects\Thing.cs", false)]
    public void GeneratedCodeIsLeftOut(string path, bool isGenerated)
    {
        Assert.Equal(isGenerated, CoveragePathMapper.IsGenerated(path));
        var result = CoverageMerger.Merge([Read(Report($"""<class name="A" filename="{path}"><lines><line number="1" hits="0" /></lines></class>"""))], Mapper(), "test", RanAt, _ => null);
        Assert.Equal(isGenerated ? 0 : 1, result.Files.Count);
    }

    // ------------------------------------------------------------------ What the editor and the pane ask

    [Fact]
    public void TheNextUncoveredStretchIsFoundEitherWay()
    {
        // 2-3 did not run; 7 ran in part and 9 not at all, with nothing that ran between them.
        var file = new FileCoverage("a.cs", true, [new(1, 1), new(2, 0), new(3, 0), new(5, 1), new(7, 1, 1, 2), new(9, 0), new(10, 1)], null);
        Assert.Equal(new int?[] { 2, 7, null }, new[] { 0, 2, 7 }.Select(line => file.NextUncoveredBlock(line, forward: true)));
        Assert.Equal(new int?[] { 7, 2, null }, new[] { 8, 7, 2 }.Select(line => file.NextUncoveredBlock(line, forward: false)));
    }

    [Fact]
    public void AnEditedFileNoLongerMatchesTheRun()
    {
        var folder = Directory.CreateTempSubdirectory("WpfStudio-Coverage-").FullName;
        try
        {
            var path = Path.Combine(folder, "Calc.cs");
            File.WriteAllText(path, "class A\r\n{\r\n}\r\n");
            var result = CoverageMerger.Merge([Read(Report($"""<class name="A" filename="{path}"><lines><line number="1" hits="1" /></lines></class>"""))], new CoveragePathMapper([path]), "test", RanAt);
            var file = result.For(path)!;
            Assert.NotNull(file.Stamp);
            Assert.Equal(new FileInfo(path).Length, file.Stamp.Length);
            // The editor's line ends do not matter; an edit does.
            Assert.True(file.Matches("class A\n{\n}\n"));
            Assert.False(file.Matches("class A\n{\n int x;\n}\n"));
            // A file that is not here has nothing to compare with.
            Assert.False(new FileCoverage("x.cs", false, [], null).Matches(""));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ChangedLinesAreCountedWhenTheyAreCode()
    {
        var result = Merge(CoverageSamples.Coverlet);
        var changed = result.CoverChanges(new Dictionary<string, IReadOnlyCollection<int>>(StringComparer.OrdinalIgnoreCase)
        {
            [Calc.ToUpperInvariant()] = [5, 9, 11, 13],
            [CalcMore] = [7],
            [@"C:\src\Shop\Lib\Unknown.cs"] = [1],
        });
        Assert.Equal((3, 4), (changed.Covered, changed.Coverable));
        Assert.Equal(new[] { Calc.ToUpperInvariant() }, changed.FilesWithUncoveredChanges);
        Assert.Equal("Lines you changed since the last commit: 3 of 4 covered (75%)", changed.Describe());
    }

    [Theory]
    [InlineData(0, "0%")]
    [InlineData(0.4, "<1%")]
    [InlineData(72.5, "73%")]
    [InlineData(99.6, "99%")]
    [InlineData(100, "100%")]
    public void ASharesIsShownInWholePercents(double percent, string shown) => Assert.Equal(shown, CoverageCounts.Format(percent));

    // ------------------------------------------------------------------ Export and keeping

    [Fact]
    public void TheExportedReportReadsBackToTheSameResult()
    {
        var result = Merge(CoverageSamples.Coverlet, CoverageSamples.Microsoft);
        using var stream = new MemoryStream();
        CoverageExport.WriteCobertura(result, stream);
        var again = CoverageMerger.Merge([CoberturaReader.Read(new MemoryStream(stream.ToArray()))], Mapper(), "test", RanAt, _ => null);

        Assert.Equal(result.Counts, again.Counts);
        Assert.Equal(Describe(result), Describe(again));
        Assert.Equal(result.Files.Select(file => (file.Path, file.Lines.Count, file.Counts)), again.Files.Select(file => (file.Path, file.Lines.Count, file.Counts)));
        static string[] Describe(CoverageResult result) => [.. result.Assemblies.SelectMany(assembly => assembly.Types.SelectMany(type =>
            type.Methods.Select(method => $"{assembly.Name} {type.Namespace} {type.Name} {method.Name}{method.Signature} {method.Counts}")))];
    }

    [Fact]
    public void TheHtmlSummaryIsWellFormedAndStandsAlone()
    {
        var result = Merge(CoverageSamples.Microsoft);
        var html = new StringWriter();
        CoverageExport.WriteHtml(result, html, "Coverage of <Shop> & co");
        var text = html.ToString();

        using (var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore }))
            while (reader.Read()) { }
        Assert.Contains("<title>Coverage of &lt;Shop&gt; &amp; co</title>", text, StringComparison.Ordinal);
        Assert.Contains("Shop.Calc.Inner", text, StringComparison.Ordinal);
        Assert.Contains("Shop.Box&lt;T&gt;", text, StringComparison.Ordinal);
        // Nothing to fetch: no script, link, image or address.
        foreach (var external in new[] { "<script", "<link", "<img", "src=", "href=", "url(", "http" }) Assert.DoesNotContain(external, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheLastResultIsKeptPerWorkspaceAndReadBack()
    {
        var data = Directory.CreateTempSubdirectory("WpfStudio-CoverageStore-").FullName;
        try
        {
            var store = new CoverageStore(data);
            var stamped = CoverageMerger.Merge([Read(CoverageSamples.Coverlet)], Mapper(), "coverlet", RanAt, path => new FileStamp(10, 20, (ulong)path.Length));
            Assert.Null(await store.LoadAsync(@"C:\src\Shop\Shop.sln", Workspace));

            await store.SaveAsync(@"C:\src\Shop\Shop.sln", stamped, ["Old.Tests ran without coverage."]);
            Assert.StartsWith(Path.Combine(data, "coverage"), store.FolderFor(@"C:\src\Shop\Shop.sln"), StringComparison.Ordinal);
            Assert.NotEqual(store.FolderFor(@"C:\src\Shop\Shop.sln"), store.FolderFor(@"C:\src\Other\Other.sln"));
            var (loaded, notes) = (await store.LoadAsync(@"C:\src\Shop\Shop.sln", Workspace))!.Value;

            Assert.Equal((RanAt, "coverlet", stamped.Counts), (loaded.RanAt, loaded.Collector, loaded.Counts));
            Assert.Equal(new[] { "Old.Tests ran without coverage." }, notes);
            Assert.Equal(new FileStamp(10, 20, (ulong)Calc.Length), loaded.For(Calc)!.Stamp);
            Assert.Equal(["Shop.Box<>", "Shop.Calc", "Shop.Calc.Inner"], loaded.Assemblies.Single().Types.Select(type => type.FullName));
            Assert.Null(await store.LoadAsync(@"C:\src\Other\Other.sln", Workspace));

            store.Delete(@"C:\src\Shop\Shop.sln");
            Assert.Null(await store.LoadAsync(@"C:\src\Shop\Shop.sln", Workspace));
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    // ------------------------------------------------------------------ Collecting

    [Fact]
    public void TheCollectorFollowsTheProjectsPackages()
    {
        var folder = Directory.CreateTempSubdirectory("WpfStudio-Collectors-").FullName;
        try
        {
            string Project(string name, string text, string? assets = null)
            {
                var directory = Path.Combine(folder, name);
                Directory.CreateDirectory(Path.Combine(directory, "obj"));
                if (assets is not null) File.WriteAllText(Path.Combine(directory, "obj", "project.assets.json"), $$"""{ "version": 3, "libraries": { {{assets}} } }""");
                var path = Path.Combine(directory, name + ".csproj");
                File.WriteAllText(path, text);
                return path;
            }
            const string Sdk = """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" /></ItemGroup></Project>""";

            Assert.Equal(CoverageCollector.Coverlet, CoverageCollectors.Choose(Project("Coverlet", Sdk, """ "coverlet.collector/6.0.4": {}, "Microsoft.NET.Test.Sdk/17.14.1": {} """)).Collector);
            Assert.Equal(CoverageCollector.Microsoft, CoverageCollectors.Choose(Project("Current", Sdk, """ "Microsoft.CodeCoverage/17.14.1": {}, "Microsoft.NET.Test.Sdk/17.14.1": {} """)).Collector);
            // Not restored: the project file says enough.
            Assert.Equal(CoverageCollector.Microsoft, CoverageCollectors.Choose(Project("NotRestored", Sdk)).Collector);
            Assert.Equal(CoverageCollector.Coverlet, CoverageCollectors.Choose(Project("CoverletReference", Sdk.Replace("</ItemGroup>", "<PackageReference Include=\"coverlet.collector\" /></ItemGroup>", StringComparison.Ordinal))).Collector);

            var old = CoverageCollectors.Choose(Project("Old", Sdk, """ "Microsoft.CodeCoverage/17.2.0": {}, "Microsoft.NET.Test.Sdk/17.2.0": {} """));
            Assert.Null(old.Collector);
            Assert.Contains("17.2.0", old.Problem, StringComparison.Ordinal);
            Assert.Contains("Update Microsoft.NET.Test.Sdk to 17.3 or later, or add the coverlet.collector package", old.Problem, StringComparison.Ordinal);

            var legacy = CoverageCollectors.Choose(Project("Legacy", """<?xml version="1.0"?><Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><Import Project="$(MSBuildToolsPath)\Microsoft.CSharp.targets" /></Project>"""));
            Assert.Null(legacy.Collector);
            Assert.Contains("SDK-style", legacy.Problem, StringComparison.Ordinal);
            Assert.Equal(CoverageCollector.Microsoft, CoverageCollectors.Choose(Project("SdkElement", """<Project><Sdk Name="Microsoft.NET.Sdk" /></Project>""")).Collector);

            // A solution's projects run in one go, and each has the Microsoft collector.
            Assert.Equal(CoverageCollector.Microsoft, CoverageCollectors.Choose(Path.Combine(folder, "Shop.sln")).Collector);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void CoverageIsAskedForAfterTheLoggersAndOnlyWhenWanted()
    {
        static string[] Arguments(CoverageOptions? coverage) => [.. BuildService.CreateTestArguments(new("Tests.csproj", Coverage: coverage), "out")];
        var plain = Arguments(null);
        Assert.DoesNotContain("--collect", plain);
        // Unresolved, it asks for nothing: the run picks the collector first.
        Assert.Equal(plain, Arguments(new()));

        var coverlet = Arguments(new(CoverageCollector.Coverlet));
        int logger = Array.LastIndexOf(coverlet, "console;verbosity=normal");
        Assert.Equal(new[] { "--collect", "XPlat Code Coverage" }, coverlet[(logger + 1)..(logger + 3)]);
        Assert.Equal(plain.Length + 2, coverlet.Length);
        Assert.Contains("Code Coverage;Format=cobertura", Arguments(new(CoverageCollector.Microsoft)));
    }
}
