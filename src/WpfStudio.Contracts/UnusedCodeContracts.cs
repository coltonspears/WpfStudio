namespace WpfStudio.Contracts;

/// <summary>
/// What Find unused code reports. Public members of an executable can only be used by the solution itself, so they are checked by
/// default; a library's public members may be used by code that is not loaded, so they are not. Enum members are often only
/// converted from numbers or text, so they are off by default too.
/// </summary>
public sealed record UnusedCodeSettings(bool ApplicationPublicMembers = true, bool LibraryPublicMembers = false, bool EnumMembers = false, bool TestOnly = true);

/// <summary>
/// One run of Find unused code over one project, or over the solution when <paramref name="ProjectPath"/> is null.
/// <paramref name="FilePath"/> limits the findings to one file of that project. Uses are always looked for in every project that
/// can see the declarations. Requests that carry the same <paramref name="RunId"/> share one snapshot of the solution and its XAML,
/// so the projects of one run are judged against the same code; <paramref name="RunSize"/> is how many requests the run makes, and
/// the snapshot is let go when that many have finished. Open XAML buffers stand in for their files.
/// </summary>
public sealed record UnusedCodeRequest(string RunId, string? ProjectPath, string? FilePath, UnusedCodeSettings Settings,
    IReadOnlyList<XamlDocumentOverlay>? XamlOverlays = null, int MaximumFindings = 5000, int RunSize = 1);

/// <summary>The groups of <see cref="UnusedCodeFinding"/>, in the order the list shows them.</summary>
public static class UnusedCodeGroups
{
    /// <summary>Nothing in C# or XAML refers to it, or only its own code, documentation or writes do.</summary>
    public const string Unused = "Unused";
    /// <summary>Only test projects refer to it.</summary>
    public const string TestsOnly = "TestsOnly";
    /// <summary>Nothing could be tied to it, but its name appears where a use could hide: a binding, a string, reflection.</summary>
    public const string Probably = "Probably";
    public static IReadOnlyList<string> All { get; } = [Unused, TestsOnly, Probably];
}

/// <summary>The kinds of declarations Find unused code reports.</summary>
public static class UnusedCodeKinds
{
    public const string Type = "Type";
    public const string Method = "Method";
    public const string Property = "Property";
    public const string Field = "Field";
    public const string Event = "Event";
    public const string EnumMember = "EnumMember";
}

/// <summary>
/// One declaration nothing uses. <paramref name="Name"/> is the declaration's name, <paramref name="Display"/> the name as the list
/// shows it (with a method's parameter types) and <paramref name="Container"/> the type (or
/// namespace) it is declared in. <paramref name="TypeKind"/> is Class, Struct, Interface, Enum, Delegate or Record for a type, and
/// null for a member. <paramref name="Reason"/> says in plain words why it is listed and, for <see cref="UnusedCodeGroups.Probably"/>,
/// where its name appears (<paramref name="Where"/>, a file and line). <paramref name="Start"/> is the offset of the name in the file
/// as analysed and <paramref name="Key"/> a stable identity for the ignore list. <paramref name="CanRemove"/> is false when removing
/// the declaration alone would not compile (a field that is written, a member tests use).
/// </summary>
public sealed record UnusedCodeFinding(string Group, string Kind, string? TypeKind, string Name, string Display, string Container, string Accessibility,
    string Reason, string? Where, string Path, int Line, int Column, int Start, int Length, string ProjectPath, string ProjectName,
    string Key, bool CanRemove = true);

/// <summary>
/// The findings of one request. <paramref name="Candidates"/> counts the declarations that were checked. <paramref name="Limits"/>
/// names what the run could not see; when it is not empty some findings may have been moved to Probably unused because of it.
/// </summary>
public sealed record UnusedCodeReport(bool Accepted, IReadOnlyList<UnusedCodeFinding> Findings, int Candidates, int Projects,
    long ElapsedMilliseconds, IReadOnlyList<string> Limits, bool Truncated = false, string? Status = null);

/// <summary>A declaration to remove, as a finding named it: its file, the offset of its name, its name and its kind.</summary>
public sealed record UnusedCodeTarget(string Path, int Start, string Name, string Kind);

/// <summary>Removes the declarations, with their attributes and documentation comments. Computes the edits only.</summary>
public sealed record UnusedCodeRemovalRequest(IReadOnlyList<UnusedCodeTarget> Targets);
