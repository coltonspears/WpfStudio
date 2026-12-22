using System.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.Behaviors;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>A <see cref="Group"/> row stands for a namespace, a trait, an outcome or a duration, when the list is grouped by one.</summary>
public enum TestNodeKind { Project, Class, Method, Case, Group }

/// <summary>A row of the Tests pane: a project, a class in it, a test, one case of a test that ran with several, or a group of them.</summary>
public sealed partial class TestNode : ObservableObject, ITreeRow
{
    internal TestNode(TestNodeKind kind, TestNode? parent, string projectPath, TestName test, string name, string detail = "")
    {
        Kind = kind;
        Parent = parent;
        ProjectPath = projectPath;
        Test = test;
        Name = name;
        Detail = detail;
        IsExpanded = kind is TestNodeKind.Project or TestNodeKind.Group;
    }

    public TestNodeKind Kind { get; }
    public TestNode? Parent { get; }
    public string ProjectPath { get; }
    /// <summary>The test this row is for, or a case of; only its class is set for a class, and neither for a project.</summary>
    public TestName Test { get; }
    public string Name { get; }
    /// <summary>Muted text after the name: the namespace of a class.</summary>
    public string Detail { get; }
    public string ToolTip => Kind switch { TestNodeKind.Project => ProjectPath, TestNodeKind.Class => Test.ClassName, TestNodeKind.Group => Name, _ => Test.FullName };

    /// <summary>Where the test is declared. Null when only a result tells of it, as for one a source generator wrote.</summary>
    public TestMethodEntry? Entry
    {
        get;
        internal set
        {
            if (field is not null && value is not null && (field.Traits ?? []).SequenceEqual(value.Traits ?? []))
            {
                field = value;
                return;
            }
            field = value;
            OnPropertyChanged(nameof(TraitText));
        }
    }

    /// <summary>The traits of a test, as "Category: Slow · Owner: Ann".</summary>
    public string TraitText => Entry?.Traits is { Count: > 0 } traits ? string.Join(" · ", traits.Select(trait => trait.ToString()).Distinct()) : "";

    /// <summary>For a project: "Microsoft.Testing.Platform" when it runs on that platform, or why it cannot run here; empty otherwise.</summary>
    [ObservableProperty]
    public partial string PlatformNote { get; internal set; } = "";

    /// <summary>The class of a test, shown beside it when the list is grouped so that the test is not under its class.</summary>
    [ObservableProperty]
    public partial string Context { get; internal set; } = "";

    /// <summary>Every row below this one; <see cref="Children"/> are those the filter lets through.</summary>
    internal List<TestNode> All { get; } = [];

    public BulkObservableCollection<TestNode> Children { get; } = [];

    IEnumerable ITreeRow.ChildRows => Children;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial TestOutcome Outcome { get; private set; }

    /// <summary>How long it took, and for a row with others below it how many of those did what.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    internal TestCounts Counts { get; private set; }

    /// <summary>True from the start of a run this test is part of until its result is there.</summary>
    internal bool IsAwaited { get; set; }

    /// <summary>What the test did when it last ran; several for one that ran with several cases.</summary>
    internal IReadOnlyList<TestResult> Results
    {
        get;
        set
        {
            field = value;
            if (Kind != TestNodeKind.Method) return;
            // A single result with a title of its own is still the test itself.
            var cases = value.Count > 1 || value is [{ Case: ['(', ..] }] ? value : [];
            if (cases.Count == 0 && All.Count == 0) return;
            var known = All.ToLookup(child => child.Name);
            All.Clear();
            foreach (var result in cases)
            {
                var name = result.Case.Length > 0 ? result.Case : result.Method;
                // The row stays the same one, so it stays selected.
                var row = known[name].FirstOrDefault(child => !All.Contains(child)) ?? new TestNode(TestNodeKind.Case, this, ProjectPath, Test, name);
                row.Results = [result];
                All.Add(row);
            }
        }
    } = [];

    /// <summary>The result to show for this row: its own, or that of the first case that failed.</summary>
    public TestResult? Result => Results.FirstOrDefault(result => result.Outcome == TestOutcome.Failed) ?? Results.FirstOrDefault();

    /// <summary>Works out this row again from its results or, for a group, from the rows below it.</summary>
    internal void Recount()
    {
        if (Kind is TestNodeKind.Method or TestNodeKind.Case)
        {
            Counts = IsAwaited ? new(Running: 1) : Results.Count == 0 ? new(NotRun: 1) : Results.Aggregate(default(TestCounts), (counts, result) => counts + TestCounts.Of(result));
            foreach (var child in All) child.Recount();
        }
        else Counts = All.Aggregate(default(TestCounts), (counts, child) => counts + child.Counts);
        Outcome = Counts.Outcome;
        bool isSingle = Kind is TestNodeKind.Case || Kind is TestNodeKind.Method && All.Count == 0;
        Summary = !isSingle ? Counts.ToString() : Outcome switch { TestOutcome.Passed or TestOutcome.Failed => TestCounts.Describe(Counts.Duration), TestOutcome.Skipped => "skipped", _ => "" };
    }

    internal IEnumerable<TestNode> Methods() => Kind == TestNodeKind.Method ? [this] : All.Where(_ => Kind != TestNodeKind.Case).SelectMany(child => child.Methods());
}

/// <summary>How many tests did what. A test that ran with several cases counts once for each.</summary>
internal readonly record struct TestCounts(int Passed = 0, int Failed = 0, int Skipped = 0, int NotRun = 0, int Running = 0, TimeSpan Duration = default)
{
    public int Total => Passed + Failed + Skipped + NotRun + Running;
    /// <summary>What a group shows: the worst of its tests, once none of them is running any more.</summary>
    public TestOutcome Outcome => Running > 0 ? TestOutcome.Running : Failed > 0 ? TestOutcome.Failed : Passed > 0 ? TestOutcome.Passed : Skipped > 0 ? TestOutcome.Skipped : TestOutcome.NotRun;

    public static TestCounts Of(TestResult result) => result.Outcome switch
    {
        TestOutcome.Passed => new(Passed: 1, Duration: result.Duration),
        TestOutcome.Failed => new(Failed: 1, Duration: result.Duration),
        TestOutcome.Skipped => new(Skipped: 1),
        _ => new(NotRun: 1)
    };

    public static TestCounts operator +(TestCounts a, TestCounts b) =>
        new(a.Passed + b.Passed, a.Failed + b.Failed, a.Skipped + b.Skipped, a.NotRun + b.NotRun, a.Running + b.Running, a.Duration + b.Duration);

    /// <summary>Only what there is, with the failures first: "2 failed · 40 passed · 3 not run".</summary>
    public override string ToString() => string.Join(" · ", new[] { (Failed, "failed"), (Passed, "passed"), (Skipped, "skipped"), (Running, "to go"), (NotRun, "not run") }
        .Where(part => part.Item1 > 0).Select(part => $"{part.Item1:N0} {part.Item2}"));

    public static string Describe(TimeSpan duration) => duration.TotalMilliseconds < 1 ? "< 1 ms" : duration.TotalSeconds < 1 ? $"{duration.TotalMilliseconds:N0} ms"
        : duration.TotalMinutes < 1 ? $"{duration.TotalSeconds:N1} s" : $"{(int)duration.TotalMinutes} min {duration.Seconds} s";
}
