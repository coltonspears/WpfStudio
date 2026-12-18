namespace WpfStudio.Contracts;

/// <summary>
/// Asks the language worker to measure one project's C# code. <paramref name="FilePath"/> limits the answer to the types
/// declared in that file. <paramref name="Generation"/> comes back unchanged, so an answer to a superseded request can be dropped.
/// </summary>
public sealed record CodeMetricsRequest(long Generation, string ProjectPath, string? FilePath = null);

/// <summary>
/// The measurements of one project, as the worker read them: per type and per member, never added up. Adding up, the
/// maintainability index and the colour bands are the caller's (<c>WpfStudio.Core.CodeMetrics</c>), so they can be tested
/// without a workspace. <paramref name="CoupledTypeNames"/> is a table the <c>Coupling</c> lists of types and members index
/// into, so a type named by a thousand members travels once. <paramref name="Accepted"/> is false when nothing was measured;
/// <paramref name="Status"/> then says why.
/// </summary>
public sealed record CodeMetricsResult(long Generation, bool Accepted, string ProjectPath, string ProjectName, IReadOnlyList<CodeMetricTypeData> Types,
    IReadOnlyList<string> CoupledTypeNames, int FilesMeasured = 0, int GeneratedFilesSkipped = 0, string? Status = null);

/// <summary>
/// One type, with all its partial declarations together. <paramref name="Name"/> includes its containing types (<c>Outer.Inner</c>);
/// <paramref name="Path"/> and <paramref name="Line"/> are the first declaration's. <paramref name="SourceLines"/> are the lines its
/// declarations span, less the lines of the types nested in them. <paramref name="Complexity"/>, <paramref name="ExecutableLines"/>
/// and <paramref name="Coupling"/> are the type's own, outside its members: field and property initializers, base types,
/// attributes and field types. <paramref name="DepthOfInheritance"/> is null for structs, enums, interfaces and delegates.
/// </summary>
public sealed record CodeMetricTypeData(string Namespace, string Name, string Kind, string Path, int Line, int Column, int? DepthOfInheritance,
    int Complexity, int SourceLines, int ExecutableLines, IReadOnlyList<int> Coupling, IReadOnlyList<CodeMetricMemberData> Members);

/// <summary>
/// A method, constructor, destructor, operator, property, indexer or event with accessors. Lambdas and local functions are part
/// of the member they are written in. <paramref name="HalsteadVolume"/> is computed from the tokens of the member's code.
/// </summary>
public sealed record CodeMetricMemberData(string Name, string Kind, string Path, int Line, int Column, int Complexity, int SourceLines, int ExecutableLines,
    double HalsteadVolume, IReadOnlyList<int> Coupling);
