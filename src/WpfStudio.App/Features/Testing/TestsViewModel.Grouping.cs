using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.Features.Api;
using WpfStudio.App.Services;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>What the Tests pane groups its tests by.</summary>
public enum TestGrouping { Project, Namespace, Class, Trait, Outcome, Duration }

/// <summary>
/// Grouping and narrowing the list. The tests stay where they are, under their projects and classes; another grouping only shows them
/// under other rows, which are made again each time the list changes. A row is under one group only, because a tree that shows the
/// same row twice selects neither: a test with several traits is under the first it carries, or under the one the trait picker names.
/// </summary>
public sealed partial class TestsViewModel
{
    /// <summary>What the trait picker shows when it narrows nothing.</summary>
    public const string AnyTrait = "Any trait";
    private const string NoTraits = "No traits";
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(1), Quick = TimeSpan.FromMilliseconds(100);
    // The rows a grouping made, by name, so that one stays open or closed and selected while the list changes under it.
    private readonly Dictionary<string, TestNode> _groups = [];

    public static IReadOnlyList<Choice<TestGrouping>> Groupings { get; } =
    [
        new(TestGrouping.Project, "Project", "Each project, then its classes"),
        new(TestGrouping.Namespace, "Namespace", "Each namespace, then its classes, whichever project they are in"),
        new(TestGrouping.Class, "Class", "Each class with tests"),
        new(TestGrouping.Trait, "Trait", "Each trait or category; a test with several is under its first, or the one picked"),
        new(TestGrouping.Outcome, "Outcome", "Failed, passed, skipped and not run"),
        new(TestGrouping.Duration, "Duration", "Slow, medium and fast, by how long each test last took"),
    ];

    [ObservableProperty]
    public partial TestGrouping GroupBy { get; set; }

    partial void OnGroupByChanged(TestGrouping value)
    {
        SelectedRow = null;
        ApplyFilter();
    }

    /// <summary>Lists only the tests that did not run yet, beside those the other chips let through.</summary>
    [ObservableProperty]
    public partial bool NotRunOnly { get; set; }

    partial void OnNotRunOnlyChanged(bool value) => ApplyFilter();

    /// <summary>Lists only the tests that took longer than a second, beside those the other chips let through.</summary>
    [ObservableProperty]
    public partial bool SlowOnly { get; set; }

    partial void OnSlowOnlyChanged(bool value) => ApplyFilter();

    /// <summary><see cref="AnyTrait"/>, then every trait the tests carry, as "Name: Value".</summary>
    public BulkObservableCollection<string> TraitChoices { get; } = [AnyTrait];

    /// <summary>The trait the list is narrowed to; <see cref="AnyTrait"/> or null for none.</summary>
    [ObservableProperty]
    public partial string? SelectedTrait { get; set; } = AnyTrait;

    partial void OnSelectedTraitChanged(string? value) => ApplyFilter();
    public bool HasTraits => TraitChoices.Count > 1;

    private string? TraitFilter => SelectedTrait is { } trait && trait != AnyTrait ? trait : null;
    /// <summary>Whether a chip, the trait, the text or a playlist narrows the list, so that a group shows only some of its tests.</summary>
    private bool IsNarrowed => FailedOnly || NotRunOnly || SlowOnly || TraitFilter is not null || !string.IsNullOrWhiteSpace(Filter) || _playlistKeys is not null;

    // By its results, so that one that failed stays while it runs again.
    private static bool Failed(TestNode test) => test.Results.Any(result => result.Outcome == TestOutcome.Failed);
    private static TimeSpan DurationOf(TestNode test) => test.Results.Aggregate(TimeSpan.Zero, (sum, result) => sum + result.Duration);

    /// <summary>The chips add to each other: failed, or not run, or slow. Without any, every test shows.</summary>
    private bool ShowsByState(TestNode test) => !(FailedOnly || NotRunOnly || SlowOnly)
        || FailedOnly && Failed(test) || NotRunOnly && test.Results.Count == 0 || SlowOnly && DurationOf(test) > Slow;

    private bool ShowsByTrait(TestNode test) => TraitFilter is not { } trait || test.Entry?.Traits is { } traits && traits.Any(one => one.ToString() == trait);

    /// <summary>Fills the trait picker from the tests, and keeps what was picked while it is still there.</summary>
    private void ReadTraitChoices()
    {
        var traits = _all.SelectMany(project => project.Methods()).SelectMany(test => test.Entry?.Traits ?? []).Select(trait => trait.ToString())
            .Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).Prepend(AnyTrait).ToArray();
        if (TraitChoices.SequenceEqual(traits)) return;
        var picked = SelectedTrait;
        TraitChoices.ReplaceAll(traits);
        // The picker can let go of its choice while its items are replaced.
        SelectedTrait = picked is not null && traits.Contains(picked) ? picked : AnyTrait;
        OnPropertyChanged(nameof(HasTraits));
    }

    /// <summary>The rows at the top of the list for a grouping other than by project. The rows below the classes were filtered already.</summary>
    private IEnumerable<TestNode> Group()
    {
        var classes = _all.SelectMany(project => project.All).Where(type => type.Children.Count > 0).ToArray();
        if (GroupBy == TestGrouping.Class) return classes.OrderBy(type => type.Name, StringComparer.OrdinalIgnoreCase).ThenBy(type => type.Detail, StringComparer.Ordinal);
        IEnumerable<(string Name, TestNode Row)> members = GroupBy switch
        {
            TestGrouping.Namespace => classes.Select(type => (type.Detail.Length > 0 ? type.Detail : "(no namespace)", type)),
            TestGrouping.Trait => classes.SelectMany(type => type.Children).Select(test => (test.Entry?.Traits is { Count: > 0 } traits ? TraitFilter ?? traits[0].ToString() : NoTraits, test)),
            TestGrouping.Outcome => classes.SelectMany(type => type.Children).Select(test => (OutcomeGroup(test.Outcome), test)),
            _ => classes.SelectMany(type => type.Children).Select(test => (DurationGroup(test), test)),
        };
        var groups = new List<TestNode>();
        foreach (var named in members.GroupBy(member => member.Name, member => member.Row, StringComparer.Ordinal))
        {
            var key = GroupBy + "|" + named.Key;
            if (!_groups.TryGetValue(key, out var group)) _groups[key] = group = new(TestNodeKind.Group, null, "", default, named.Key);
            group.All.Clear();
            group.All.AddRange(named);
            Show(group.Children, group.All);
            group.Recount();
            groups.Add(group);
        }
        return groups.OrderBy(group => Rank(group.Name)).ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase);
    }

    private static string OutcomeGroup(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Failed => "Failed", TestOutcome.Running => "Running", TestOutcome.Passed => "Passed", TestOutcome.Skipped => "Skipped", _ => "Not run"
    };

    private static string DurationGroup(TestNode test) => test.Results.Count == 0 || test.Outcome is TestOutcome.Skipped ? "Not run"
        : DurationOf(test) is var duration && duration > Slow ? "Slow: over 1 s" : duration >= Quick ? "Medium: 100 ms to 1 s" : "Fast: under 100 ms";

    /// <summary>Groups in the order they are thought about in: trouble first, and what has no group of its own last.</summary>
    private static int Rank(string group) => group switch
    {
        "Failed" or "Slow: over 1 s" => 0, "Running" or "Medium: 100 ms to 1 s" => 1, "Passed" or "Fast: under 100 ms" => 2, "Skipped" => 3,
        "Not run" or NoTraits or "(no namespace)" => 9, _ => 5
    };

    /// <summary>
    /// The tests a row stands for. A group runs the tests it shows, by name; a group of one trait that nothing else narrows runs the tests
    /// that carry it, so that one the list does not know of yet runs with them.
    /// </summary>
    private IReadOnlyList<TestKey> KeysOf(TestNode row)
    {
        if (row.Kind != TestNodeKind.Group) return [KeyOf(row)];
        if (GroupBy == TestGrouping.Trait && row.Name != NoTraits && !IsNarrowed) return [new(Trait: row.Name)];
        return [.. Shown(row).Distinct().Select(KeyOf)];
    }

    private static IEnumerable<TestNode> Shown(TestNode row) => row.Kind == TestNodeKind.Method ? [row] : row.Children.SelectMany(Shown);

    /// <summary>
    /// The filter for the chosen tests of one project. Tests chosen by a trait run by the trait, in the terms of their framework, and by
    /// name as well, so that they run even where a framework reads the trait differently.
    /// </summary>
    private static string? FilterFor(IReadOnlyList<TestKey> keys, IReadOnlyList<TestNode> chosen)
    {
        var byName = TestFilter.ForMethods(chosen.Select(test => test.Test));
        var named = keys.Where(key => key.Trait is not null).Select(key => key.Trait).ToHashSet(StringComparer.Ordinal);
        if (named.Count == 0 || byName is null || keys.Any(key => key.Trait is null)) return byName;
        var traits = chosen.SelectMany(test => test.Entry?.Traits ?? []).Where(trait => named.Contains(trait.ToString())).ToArray();
        return TestFilter.ForTraits(traits) is { } byTrait ? byTrait + "|" + byName : byName;
    }
}
