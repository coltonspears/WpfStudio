using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.Core.Tests;

/// <summary>
/// A folder already shown nested that gains or loses files one at a time ends as planning it from scratch shows it,
/// whatever the order, with no file nested under itself.
/// </summary>
public sealed class FileNestingReplanTests
{
    private const FileNestingMode Vs = FileNestingMode.VisualStudio, Partial = FileNestingMode.WithPartialFiles;

    /// <summary>What the tree shows: each file of the folder and the file it is under, null for one on its own.</summary>
    private static Dictionary<string, string?> Shown() => new(StringComparer.OrdinalIgnoreCase);

    private static void Apply(Dictionary<string, string?> shown, FileNestingMode mode, IReadOnlyDictionary<string, string>? links)
    {
        foreach (var move in FileNestingRules.Replan(shown, mode, links)) shown[move.Name] = move.Parent;
    }

    private static void Add(Dictionary<string, string?> shown, string name, FileNestingMode mode, IReadOnlyDictionary<string, string>? links)
    {
        // A new file arrives on its own in the folder, as the tree first puts it, and the folder is planned again.
        shown[name] = null;
        Apply(shown, mode, links);
    }

    private static void Remove(Dictionary<string, string?> shown, string name, FileNestingMode mode, IReadOnlyDictionary<string, string>? links)
    {
        shown.Remove(name);
        // What was under the removed file comes back out into the folder first, as the tree takes it out.
        foreach (var orphan in shown.Where(file => string.Equals(file.Value, name, StringComparison.OrdinalIgnoreCase)).Select(file => file.Key).ToArray()) shown[orphan] = null;
        Apply(shown, mode, links);
    }

    /// <summary>Every file reaches the folder by going up through its parents, which are all files of the folder.</summary>
    private static void AssertReachable(Dictionary<string, string?> shown)
    {
        foreach (var name in shown.Keys)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
            for (var parent = shown[name]; parent is not null; parent = shown[parent])
            {
                Assert.True(shown.ContainsKey(parent), $"{name} is under {parent}, which the folder does not have");
                Assert.True(seen.Add(parent), $"{name} is nested under itself through {parent}");
            }
        }
    }

    private static void AssertAsPlanned(Dictionary<string, string?> shown, FileNestingMode mode, IReadOnlyDictionary<string, string>? links)
    {
        AssertReachable(shown);
        var plan = FileNestingRules.Plan(shown.Keys, mode, links);
        foreach (var (name, parent) in shown) Assert.Equal(plan.ParentOf(name), parent, StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> Links(params (string Child, string Parent)[] links) =>
        links.ToDictionary(link => link.Child, link => link.Parent, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void AddingAFileBetweenTwoThatTheProjectFileTiedTheOtherWayKeepsAllThreeReachable()
    {
        var links = Links(("Shell.cs", "Shell.Tools.Extra.cs"));
        var first = FileNestingRules.Plan(["Shell.cs", "Shell.Tools.Extra.cs"], Partial, links);
        var shown = Shown();
        shown["Shell.cs"] = first.ParentOf("Shell.cs");
        shown["Shell.Tools.Extra.cs"] = first.ParentOf("Shell.Tools.Extra.cs");
        // The project file's link wins and the opposite naming rule gives way.
        Assert.Equal("Shell.Tools.Extra.cs", shown["Shell.cs"]);
        Assert.Null(shown["Shell.Tools.Extra.cs"]);

        Add(shown, "Shell.Tools.cs", Partial, links);

        AssertAsPlanned(shown, Partial, links);
        Assert.Contains(shown, file => file.Value is null);
        Assert.Equal(3, shown.Count);
    }

    [Fact]
    public void ANewFileThatTakesInFilesAlreadyNestedElsewhereMovesThemAsAFreshPlanDoes()
    {
        var shown = Shown();
        foreach (var name in new[] { "site.scss", "site.min.css" }) Add(shown, name, Vs, null);
        Assert.Null(shown["site.min.css"]);
        Add(shown, "site.css", Vs, null);
        Assert.Equal("site.scss", shown["site.css"]);
        Assert.Equal("site.css", shown["site.min.css"]);
        AssertAsPlanned(shown, Vs, null);
    }

    [Fact]
    public void NothingMovesWhenTheTreeAlreadyShowsThePlan()
    {
        var names = new[] { "Page.xaml", "Page.xaml.cs", "Resources.resx", "Resources.Designer.cs" };
        var plan = FileNestingRules.Plan(names, Vs);
        var shown = Shown();
        foreach (var name in names) shown[name] = plan.ParentOf(name);
        Assert.Empty(FileNestingRules.Replan(shown, Vs));
    }

    [Fact]
    public void OffTakesEveryNestedFileOutIntoTheFolder()
    {
        var shown = Shown();
        shown["Page.xaml"] = null;
        shown["Page.xaml.cs"] = "Page.xaml";
        Assert.Equal([new FileNestingMove("Page.xaml.cs", null)], FileNestingRules.Replan(shown, FileNestingMode.Off));
    }

    public static TheoryData<string, FileNestingMode, string> Folders() => new()
    {
        { "Shell.cs|Shell.Tools.cs|Shell.Tools.Extra.cs|Shell.Other.cs", Partial, "Shell.cs>Shell.Tools.Extra.cs" },
        { "Shell.cs|Shell.Tools.cs|Shell.Tools.Extra.cs", Partial, "Shell.Tools.cs>Shell.Tools.Extra.cs|Shell.Tools.Extra.cs>Shell.cs" },
        { "site.scss|site.css|site.min.css|site.css.map|site.js|site.min.js|site.js.map", Vs, "" },
        { "appsettings.json|appsettings.Development.json|appsettings.Development.Local.json|appsettings.Production.json", Vs, "" },
        { "Page.xaml|Page.xaml.cs|Page.g.cs|Page.cs|Page.g.i.cs|Resources.resx|Resources.Designer.cs|Resources.cs", Vs, "Resources.resx>Page.xaml" },
        { "A.cs|A.B.cs|A.B.C.cs|A.B.C.D.cs|A.C.cs", Partial, "A.cs>A.B.C.D.cs|A.B.C.cs>A.C.cs" },
        { "Report.tt|Report.cs|Report.Designer.cs|Report.xsd|Report.resx", Vs, "Report.tt>Report.Designer.cs" },
    };

    [Theory]
    [MemberData(nameof(Folders))]
    public void AddingTheFilesOneAtATimeInAnyOrderGivesTheTreeOfPlanningThemAllAtOnce(string files, FileNestingMode mode, string declared)
    {
        var names = files.Split('|');
        var links = declared.Length == 0 ? null : Links([.. declared.Split('|').Select(link => link.Split('>')).Select(pair => (pair[0], pair[1]))]);
        var full = FileNestingRules.Plan(names, mode, links);
        // Every rotation of the names, forwards and backwards, and the even places before the odd ones: parents before,
        // after and between the files that go under them.
        var reversed = names.Reverse().ToArray();
        var orders = new List<string[]>();
        for (var shift = 0; shift < names.Length; shift++)
        {
            orders.Add([.. names.Skip(shift), .. names.Take(shift)]);
            orders.Add([.. reversed.Skip(shift), .. reversed.Take(shift)]);
        }
        orders.Add([.. names.Where((_, index) => index % 2 == 0), .. names.Where((_, index) => index % 2 == 1)]);
        orders.Add([.. reversed.Where((_, index) => index % 2 == 1), .. reversed.Where((_, index) => index % 2 == 0)]);
        foreach (var order in orders)
        {
            var shown = Shown();
            foreach (var name in order)
            {
                Add(shown, name, mode, links);
                AssertAsPlanned(shown, mode, links);
            }
            foreach (var name in names) Assert.Equal(full.ParentOf(name), shown[name], StringComparer.OrdinalIgnoreCase);

            // Taking them away again, in the same order, keeps the folder as planned at every step.
            foreach (var name in order.Take(order.Length - 1))
            {
                Remove(shown, name, mode, links);
                AssertAsPlanned(shown, mode, links);
            }
        }
    }
}
