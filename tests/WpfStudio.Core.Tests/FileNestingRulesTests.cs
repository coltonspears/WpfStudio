using System.Diagnostics;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.Core.Tests;

public sealed class FileNestingRulesTests
{
    private const FileNestingMode Off = FileNestingMode.Off, Vs = FileNestingMode.VisualStudio, Partial = FileNestingMode.WithPartialFiles;

    /// <summary>The parent of <paramref name="file"/> in a folder that also holds the files in <paramref name="others"/>, separated by '|'.</summary>
    private static string? ParentIn(string file, FileNestingMode mode, string others) =>
        FileNestingRules.Plan([.. others.Split('|', StringSplitOptions.RemoveEmptyEntries), file], mode).ParentOf(file);

    [Theory]
    // A second extension added to the main file's name.
    [InlineData("MainWindow.xaml.cs", Vs, "MainWindow.xaml", "MainWindow.xaml")]
    [InlineData("MainWindow.xaml.vb", Vs, "MainWindow.xaml", "MainWindow.xaml")]
    [InlineData("Counter.razor.cs", Vs, "Counter.razor", "Counter.razor")]
    [InlineData("Counter.razor.css", Vs, "Counter.razor", "Counter.razor")]
    [InlineData("Index.cshtml.cs", Vs, "Index.cshtml", "Index.cshtml")]
    [InlineData("site.js.map", Vs, "site.js", "site.js")]
    [InlineData("site.css.map", Vs, "site.css", "site.css")]
    [InlineData("Foo.xaml.cs", Vs, "", null)]
    [InlineData("Foo.xaml.cs", Vs, "Foo.cs|Bar.xaml", null)]
    [InlineData("Counter.razor.cs", Vs, "Counter.cs", null)]
    [InlineData("site.js.map", Vs, "site.css", null)]
    [InlineData("notes.txt.bak", Vs, "notes.txt", null)]
    // Designer files: a resource file first, then settings, then a form, then a typed dataset.
    [InlineData("Resources.Designer.cs", Vs, "Resources.resx", "Resources.resx")]
    [InlineData("Settings.Designer.cs", Vs, "Settings.settings", "Settings.settings")]
    [InlineData("Form1.Designer.cs", Vs, "Form1.cs", "Form1.cs")]
    [InlineData("DataSet1.Designer.cs", Vs, "DataSet1.xsd", "DataSet1.xsd")]
    [InlineData("Strings.Designer.vb", Vs, "Strings.resx", "Strings.resx")]
    [InlineData("Foo.Designer.cs", Vs, "Foo.resx|Foo.cs", "Foo.resx")]
    [InlineData("Foo.Designer.cs", Vs, "Foo.cs|Foo.settings", "Foo.settings")]
    [InlineData("Foo.Designer.cs", Vs, "Foo.xsd|Foo.cs", "Foo.cs")]
    [InlineData("Foo.Designer.cs", Vs, "Bar.resx|Bar.cs", null)]
    [InlineData("Foo.Designer.txt", Vs, "Foo.resx", null)]
    // Generated C# under its source.
    [InlineData("View.g.cs", Vs, "View.cs", "View.cs")]
    [InlineData("View.g.i.cs", Vs, "View.cs", "View.cs")]
    [InlineData("View.generated.cs", Vs, "View.cs", "View.cs")]
    [InlineData("View.g.cs", Vs, "View.xaml", null)]
    [InlineData("View.g.vb", Vs, "View.vb", null)]
    // A T4 template's output under the template.
    [InlineData("Model.cs", Vs, "Model.tt", "Model.tt")]
    [InlineData("Model.vb", Vs, "Model.tt", "Model.tt")]
    [InlineData("Model.cs", Vs, "Other.tt", null)]
    // Path segments: environment and build variants of JSON and config files.
    [InlineData("appsettings.Development.json", Vs, "appsettings.json", "appsettings.json")]
    [InlineData("appsettings.Development.json", Vs, "", null)]
    [InlineData("appsettings.Development.json", Vs, "appsettings.config", null)]
    [InlineData("web.Release.config", Vs, "web.config", "web.config")]
    [InlineData("a.b.c.json", Vs, "a.b.json|a.json", "a.b.json")]
    [InlineData("a.b.c.json", Vs, "a.json", "a.json")]
    [InlineData("a.b.json", Vs, "a.b.c.json|a.json", "a.json")]
    [InlineData("launchSettings.json", Vs, "launch.json", null)]
    [InlineData(".eslintrc.local.json", Vs, ".eslintrc.json", ".eslintrc.json")]
    // Minified files and compiled style sheets.
    [InlineData("site.min.js", Vs, "site.js", "site.js")]
    [InlineData("site.min.css", Vs, "site.css", "site.css")]
    [InlineData("site.min.js", Vs, "site.css", null)]
    [InlineData("site.css", Vs, "site.scss", "site.scss")]
    [InlineData("site.css", Vs, "site.less", "site.less")]
    [InlineData("site.css", Vs, "site.less|site.scss", "site.scss")]
    [InlineData("site.css", Vs, "other.scss", null)]
    [InlineData("site.js", Vs, "site.scss", null)]
    // Partial-class files only in their own mode.
    [InlineData("Shell.Tools.cs", Vs, "Shell.cs", null)]
    [InlineData("Shell.Tools.cs", Partial, "Shell.cs", "Shell.cs")]
    [InlineData("Shell.Tools.Extra.cs", Partial, "Shell.Tools.cs|Shell.cs", "Shell.Tools.cs")]
    [InlineData("Shell.Tools.Extra.cs", Partial, "Shell.cs", "Shell.cs")]
    [InlineData("Shell.Tools.vb", Partial, "Shell.vb", "Shell.vb")]
    [InlineData("Shell.Tools.cs", Partial, "Shell.vb", null)]
    [InlineData("Unrelated.Part.cs", Partial, "Other.cs", null)]
    [InlineData("Shell.cs", Partial, "Shell.Tools.cs", null)]
    [InlineData("Resources.Designer.cs", Partial, "Resources.resx|Resources.cs", "Resources.resx")]
    [InlineData("MainWindow.xaml.cs", Partial, "MainWindow.xaml", "MainWindow.xaml")]
    // Names compare without regard to case; the parent is named as the folder spells it.
    [InlineData("MAINWINDOW.XAML.CS", Vs, "MainWindow.xaml", "MainWindow.xaml")]
    [InlineData("resources.designer.cs", Vs, "Resources.resx", "Resources.resx")]
    [InlineData("Appsettings.development.JSON", Vs, "appsettings.json", "appsettings.json")]
    [InlineData("shell.tools.cs", Partial, "Shell.cs", "Shell.cs")]
    // Off nests nothing.
    [InlineData("MainWindow.xaml.cs", Off, "MainWindow.xaml", null)]
    [InlineData("Resources.Designer.cs", Off, "Resources.resx", null)]
    [InlineData("Shell.Tools.cs", Off, "Shell.cs", null)]
    // Names with no extension, or nothing but an extension, stand on their own.
    [InlineData("Makefile", Partial, "Makefile.cs", null)]
    [InlineData(".editorconfig", Partial, ".cs", null)]
    public void NestsUnderTheFileItBelongsTo(string file, FileNestingMode mode, string others, string? expected) =>
        Assert.Equal(expected, ParentIn(file, mode, others));

    [Fact]
    public void ANestedFileCanHaveNestedFilesOfItsOwn()
    {
        var plan = FileNestingRules.Plan(["appsettings.json", "appsettings.Staging.json", "appsettings.Staging.Local.json", "Strings.resx", "Strings.Designer.cs", "site.scss", "site.css", "site.min.css"], Vs);
        Assert.Equal(["appsettings.Staging.json", "appsettings.json"], plan.AncestorsOf("appsettings.Staging.Local.json"));
        Assert.Equal(["site.css", "site.scss"], plan.AncestorsOf("site.min.css"));
        Assert.Equal("Strings.resx", plan.ParentOf("Strings.Designer.cs"));
        Assert.Null(plan.ParentOf("appsettings.json"));
        Assert.Null(plan.ParentOf("Strings.resx"));
    }

    [Fact]
    public void AFolderPlanListsOnlyNestedFiles()
    {
        var plan = FileNestingRules.Plan(["App.xaml", "App.xaml.cs", "MainWindow.xaml", "MainWindow.xaml.cs", "Program.cs", "README.md"], Vs);
        Assert.Equal(2, plan.Parents.Count);
        Assert.Equal("App.xaml", plan.ParentOf("app.xaml.cs"));
        Assert.Empty(FileNestingRules.Plan(["App.xaml", "App.xaml.cs"], Off).Parents);
    }

    [Fact]
    public void TheSameNameTwiceCountsOnce()
    {
        var plan = FileNestingRules.Plan(["View.xaml", "view.XAML", "View.xaml.cs", "", "View.xaml.cs"], Vs);
        Assert.Equal("View.xaml", plan.ParentOf("View.xaml.cs"));
        Assert.Single(plan.Parents);
    }

    [Fact]
    public void DependentUponWinsOverTheRules()
    {
        var plan = FileNestingRules.Plan(["Foo.xaml", "Foo.xaml.cs", "Bar.cs", "Report.cs"], Partial,
            new Dictionary<string, string> { ["Foo.xaml.cs"] = "Bar.cs", ["Report.cs"] = "Foo.xaml" });
        Assert.Equal("Bar.cs", plan.ParentOf("Foo.xaml.cs"));
        Assert.Equal("Foo.xaml", plan.ParentOf("Report.cs"));
    }

    [Fact]
    public void DependentUponComparesWithoutRegardToCaseAndToleratesSpaces()
    {
        var plan = FileNestingRules.Plan(["Strings.resx", "Strings.cs"], Vs, new Dictionary<string, string> { ["STRINGS.CS"] = "  strings.RESX " });
        Assert.Equal("Strings.resx", plan.ParentOf("Strings.cs"));
    }

    [Fact]
    public void DependentUponAMissingFileLeavesTheRulesToDecide()
    {
        var plan = FileNestingRules.Plan(["Foo.xaml", "Foo.xaml.cs", "Lonely.cs"], Vs,
            new Dictionary<string, string> { ["Foo.xaml.cs"] = "Gone.xaml", ["Lonely.cs"] = "Missing.resx" });
        Assert.Equal("Foo.xaml", plan.ParentOf("Foo.xaml.cs"));
        Assert.Null(plan.ParentOf("Lonely.cs"));
    }

    [Fact]
    public void DependentUponItselfIsIgnored()
    {
        var plan = FileNestingRules.Plan(["Self.cs", "Self.xaml.cs", "Self.xaml"], Vs, new Dictionary<string, string> { ["Self.cs"] = "self.cs", ["Self.xaml.cs"] = "Self.xaml.cs" });
        Assert.Null(plan.ParentOf("Self.cs"));
        Assert.Equal("Self.xaml", plan.ParentOf("Self.xaml.cs"));
    }

    [Fact]
    public void DependentUponIsIgnoredWhenNestingIsOff() =>
        Assert.Empty(FileNestingRules.Plan(["A.cs", "B.cs"], Off, new Dictionary<string, string> { ["A.cs"] = "B.cs" }).Parents);

    [Fact]
    public void TwoFilesThatDependUponEachOtherDoNotFormACycle()
    {
        var plan = FileNestingRules.Plan(["A.cs", "B.cs"], Vs, new Dictionary<string, string> { ["A.cs"] = "B.cs", ["B.cs"] = "A.cs" });
        Assert.Single(plan.Parents);
        Assert.All(new[] { "A.cs", "B.cs" }, name => Assert.True(plan.AncestorsOf(name).Count() <= 1));
    }

    [Fact]
    public void ALongerCycleLosesOneLinkOnly()
    {
        var plan = FileNestingRules.Plan(["A.cs", "B.cs", "C.cs", "D.cs"], Vs,
            new Dictionary<string, string> { ["A.cs"] = "B.cs", ["B.cs"] = "C.cs", ["C.cs"] = "A.cs", ["D.cs"] = "A.cs" });
        Assert.Equal(3, plan.Parents.Count);
        foreach (var name in new[] { "A.cs", "B.cs", "C.cs", "D.cs" })
            Assert.DoesNotContain(name, plan.AncestorsOf(name));
    }

    [Fact]
    public void ACycleThroughARuleDropsTheRuleAndKeepsTheProjectFilesLink()
    {
        // The project puts Foo.cs under Foo.Part.cs, and the partial-file rule would put Foo.Part.cs under Foo.cs.
        var plan = FileNestingRules.Plan(["Foo.cs", "Foo.Part.cs"], Partial, new Dictionary<string, string> { ["Foo.cs"] = "Foo.Part.cs" });
        Assert.Equal("Foo.Part.cs", plan.ParentOf("Foo.cs"));
        Assert.Null(plan.ParentOf("Foo.Part.cs"));
    }

    [Fact]
    public void WhichLinkACycleLosesDoesNotDependOnTheOrderTheFilesAreListedIn()
    {
        // Two naming-rule links and one from the project file close one cycle; the rule link of the first file by name goes.
        string[] names = ["Shell.cs", "Shell.Tools.cs", "Shell.Tools.Extra.cs", "Shell.Other.cs"];
        var links = new Dictionary<string, string> { ["Shell.cs"] = "Shell.Tools.Extra.cs" };
        var expected = FileNestingRules.Plan(names, Partial, links).Parents.OrderBy(link => link.Key, StringComparer.Ordinal).ToArray();
        Assert.Equal(new Dictionary<string, string> { ["Shell.cs"] = "Shell.Tools.Extra.cs", ["Shell.Tools.Extra.cs"] = "Shell.Tools.cs", ["Shell.Other.cs"] = "Shell.cs" }.OrderBy(link => link.Key, StringComparer.Ordinal), expected);
        for (var shift = 1; shift < names.Length; shift++)
        {
            string[] order = [.. names.Skip(shift), .. names.Take(shift)];
            Assert.Equal(expected, FileNestingRules.Plan(order, Partial, links).Parents.OrderBy(link => link.Key, StringComparer.Ordinal));
            Assert.Equal(expected, FileNestingRules.Plan(order.Reverse(), Partial, links).Parents.OrderBy(link => link.Key, StringComparer.Ordinal));
        }
    }

    [Fact]
    public void NoFileIsEverItsOwnAncestor()
    {
        string[] names = ["a.json", "a.b.json", "a.b.c.json", "X.cs", "X.Part.cs", "X.tt", "X.g.cs", "site.scss", "site.css", "site.min.css", "site.css.map", "Y.xaml", "Y.xaml.cs"];
        var plan = FileNestingRules.Plan(names, Partial, new Dictionary<string, string> { ["X.tt"] = "X.Part.cs", ["site.scss"] = "site.min.css" });
        foreach (var name in names) Assert.DoesNotContain(name, plan.AncestorsOf(name), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void TenThousandFilesInOneFolderArePlannedWellUnderASecond()
    {
        var names = new List<string>(10_000);
        for (var i = 0; i < 2_000; i++)
            names.AddRange([$"View{i}.xaml", $"View{i}.xaml.cs", $"Model{i}.cs", $"Model{i}.Part.cs", $"settings{i}.Local.json"]);
        FileNestingRules.Plan(names.Take(10), Partial);
        var clock = Stopwatch.StartNew();
        var plan = FileNestingRules.Plan(names, Partial);
        clock.Stop();
        Assert.Equal(4_000, plan.Parents.Count);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"Planning 10,000 files took {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void ModesHaveDistinctWords()
    {
        Assert.Equal([Off, Vs, Partial], FileNestingModes.All);
        Assert.Equal(3, FileNestingModes.All.Select(FileNestingModes.Label).Distinct().Count());
        Assert.Equal("As Visual Studio does", FileNestingModes.Label(Vs));
        Assert.All(FileNestingModes.All, mode => Assert.NotEmpty(FileNestingModes.Description(mode)));
        Assert.Equal(3, FileNestingModes.All.Select(FileNestingModes.Status).Distinct().Count());
    }
}
