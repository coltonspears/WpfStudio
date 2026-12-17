namespace WpfStudio.Contracts;

/// <summary>The test framework an attribute comes from, which decides how a run picks tests out by it.</summary>
public enum TestFramework { XUnit, NUnit, MSTest }

/// <summary>
/// A name and value a test carries in its attributes: xUnit's Trait, NUnit's Category and Property, MSTest's TestCategory, TestProperty and
/// Priority. Categories are all called Category, whichever framework, so that they group together.
/// </summary>
public sealed record TestTrait(string Name, string Value, TestFramework Framework)
{
    public override string ToString() => Name + ": " + Value;
}

/// <summary>
/// Which tests to run for the files in <paramref name="ChangedPaths"/>: edited, saved, added or deleted since a baseline the caller chose.
/// <paramref name="Budget"/> is how many source files the search for uses of changed types may read before it gives up narrowing.
/// </summary>
public sealed record AffectedTestsRequest(IReadOnlyList<string> ChangedPaths, int Budget = AffectedTestsRequest.DefaultBudget)
{
    public const int DefaultBudget = 4_000;
}

/// <summary>One test to run, named as in <see cref="TestMethodEntry"/>.</summary>
public sealed record AffectedTest(string ProjectPath, string ClassName, string Method);

/// <summary>
/// The tests the changed files can affect. <paramref name="ChangedFiles"/> counts the files that belong to a loaded project;
/// <paramref name="Ignored"/> are the others, which no test depends on as far as the projects tell. <paramref name="IsNarrowed"/> is false
/// when the search for uses gave up on its budget, and every test of each project that depends on a change is listed instead.
/// </summary>
public sealed record AffectedTestsResult(IReadOnlyList<AffectedTest> Tests, int ChangedFiles, IReadOnlyList<string> Ignored, bool IsNarrowed = true, string? Status = null)
{
    public int Projects => Tests.Select(test => test.ProjectPath).Distinct(StringComparer.OrdinalIgnoreCase).Count();
}
