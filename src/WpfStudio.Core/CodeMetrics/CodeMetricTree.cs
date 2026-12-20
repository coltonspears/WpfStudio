using WpfStudio.Contracts;

namespace WpfStudio.Core.CodeMetrics;

public enum CodeMetricLevel { Project, Namespace, Type, Member }

/// <summary>Visual Studio's maintainability bands: 20 to 100 is good, 10 to 19 moderate, below 10 poor.</summary>
public enum CodeMetricBand { Good, Moderate, Poor }

/// <summary>One row of the metrics tree: a project, namespace, type or member, with its numbers already added up.</summary>
public sealed class CodeMetricNode
{
    internal CodeMetricNode(CodeMetricLevel level, string name, string kind, string? path, int line, int column)
    {
        Level = level;
        Name = name;
        Kind = kind;
        Path = path;
        Line = line;
        Column = column;
    }

    public CodeMetricLevel Level { get; }
    public string Name { get; }
    /// <summary>Project, Namespace, Class, Record, Struct, Interface, Enum, Delegate, Method, Constructor, Property and the like.</summary>
    public string Kind { get; }
    /// <summary>Where the declaration is, for types and members; the project file for a project; null for a namespace.</summary>
    public string? Path { get; }
    public int Line { get; }
    public int Column { get; }
    public int MaintainabilityIndex { get; internal set; }
    public int CyclomaticComplexity { get; internal set; }
    /// <summary>Null where there is none: members, and types that are not classes.</summary>
    public int? DepthOfInheritance { get; internal set; }
    public int ClassCoupling { get; internal set; }
    public int SourceLines { get; internal set; }
    public int ExecutableLines { get; internal set; }
    public CodeMetricNode? Parent { get; private set; }
    public IReadOnlyList<CodeMetricNode> Children => _children;
    public CodeMetricBand Band => CodeMetricMath.Band(MaintainabilityIndex);
    /// <summary>Whether opening the row has somewhere to go.</summary>
    public bool HasDeclaration => Level is CodeMetricLevel.Type or CodeMetricLevel.Member && Path is not null && Line > 0;

    private readonly List<CodeMetricNode> _children = [];

    internal void Add(CodeMetricNode child)
    {
        child.Parent = this;
        _children.Add(child);
    }

    /// <summary>The row and every row under it, parents first.</summary>
    public IEnumerable<CodeMetricNode> DescendantsAndSelf()
    {
        yield return this;
        foreach (var child in _children)
            foreach (var node in child.DescendantsAndSelf()) yield return node;
    }

    /// <summary>The nearest row above, or this one, at <paramref name="level"/>.</summary>
    public CodeMetricNode? Ancestor(CodeMetricLevel level)
    {
        for (var node = this; node is not null; node = node.Parent) if (node.Level == level) return node;
        return null;
    }

    public override string ToString() => $"{Level} {Name}";
}

/// <summary>
/// Adds up what the language worker measured, as Visual Studio does: complexity and lines are summed; maintainability is the
/// rounded average of the rows directly below (a type without members has 100); depth of inheritance is the deepest below;
/// class coupling counts the distinct types used anywhere below, so a type used by two members counts once.
/// </summary>
public static class CodeMetricTree
{
    public const string GlobalNamespace = "(global namespace)";

    public static CodeMetricNode Build(CodeMetricsResult result)
    {
        var project = new CodeMetricNode(CodeMetricLevel.Project, result.ProjectName, "Project", result.ProjectPath, 0, 0);
        var projectCoupling = new HashSet<int>();
        foreach (var group in result.Types.GroupBy(type => type.Namespace, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var ns = new CodeMetricNode(CodeMetricLevel.Namespace, group.Key.Length == 0 ? GlobalNamespace : group.Key, "Namespace", null, 0, 0);
            var nsCoupling = new HashSet<int>();
            foreach (var data in group.OrderBy(type => type.Name, StringComparer.Ordinal))
            {
                var type = new CodeMetricNode(CodeMetricLevel.Type, data.Name, data.Kind, data.Path, data.Line, data.Column)
                {
                    DepthOfInheritance = data.DepthOfInheritance, SourceLines = data.SourceLines,
                    CyclomaticComplexity = data.Complexity, ExecutableLines = data.ExecutableLines
                };
                var typeCoupling = new HashSet<int>(data.Coupling);
                foreach (var memberData in data.Members)
                {
                    var member = new CodeMetricNode(CodeMetricLevel.Member, memberData.Name, memberData.Kind, memberData.Path, memberData.Line, memberData.Column)
                    {
                        MaintainabilityIndex = CodeMetricMath.MaintainabilityIndex(memberData.HalsteadVolume, memberData.Complexity, memberData.ExecutableLines),
                        CyclomaticComplexity = memberData.Complexity, ClassCoupling = memberData.Coupling.Distinct().Count(),
                        SourceLines = memberData.SourceLines, ExecutableLines = memberData.ExecutableLines
                    };
                    type.Add(member);
                    type.CyclomaticComplexity += member.CyclomaticComplexity;
                    type.ExecutableLines += member.ExecutableLines;
                    typeCoupling.UnionWith(memberData.Coupling);
                }
                type.MaintainabilityIndex = type.Children.Count == 0 ? 100 : CodeMetricMath.RoundedAverage(type.Children.Select(member => member.MaintainabilityIndex));
                type.ClassCoupling = typeCoupling.Count;
                nsCoupling.UnionWith(typeCoupling);
                ns.Add(type);
            }
            Total(ns, nsCoupling);
            projectCoupling.UnionWith(nsCoupling);
            project.Add(ns);
        }
        Total(project, projectCoupling);
        return project;
    }

    private static void Total(CodeMetricNode node, HashSet<int> coupling)
    {
        node.ClassCoupling = coupling.Count;
        node.CyclomaticComplexity = node.Children.Sum(child => child.CyclomaticComplexity);
        node.SourceLines = node.Children.Sum(child => child.SourceLines);
        node.ExecutableLines = node.Children.Sum(child => child.ExecutableLines);
        node.DepthOfInheritance = node.Children.Max(child => child.DepthOfInheritance);
        node.MaintainabilityIndex = node.Children.Count == 0 ? 100 : CodeMetricMath.RoundedAverage(node.Children.Select(child => child.MaintainabilityIndex));
    }
}

/// <summary>The formulas, apart from the tree, so each can be checked by hand.</summary>
public static class CodeMetricMath
{
    /// <summary>
    /// Visual Studio's maintainability index: 171 − 5.2 ln(Halstead volume) − 0.23 × cyclomatic complexity − 16.2 ln(lines of
    /// executable code), scaled to 0–100 and rounded. A logarithm of less than 1 counts as 0, so an empty member has 100.
    /// </summary>
    public static int MaintainabilityIndex(double halsteadVolume, int complexity, int executableLines)
    {
        double value = 171 - 5.2 * Ln(halsteadVolume) - 0.23 * complexity - 16.2 * Ln(executableLines);
        return (int)Math.Round(Math.Clamp(value * 100 / 171, 0, 100), MidpointRounding.AwayFromZero);
        static double Ln(double x) => x <= 1 ? 0 : Math.Log(x);
    }

    /// <summary>The average, rounded half away from zero; 100 for no values.</summary>
    public static int RoundedAverage(IEnumerable<int> values)
    {
        long total = 0;
        int count = 0;
        foreach (var value in values)
        {
            total += value;
            count++;
        }
        return count == 0 ? 100 : (int)Math.Round((double)total / count, MidpointRounding.AwayFromZero);
    }

    public static CodeMetricBand Band(int maintainabilityIndex) => maintainabilityIndex >= 20 ? CodeMetricBand.Good
        : maintainabilityIndex >= 10 ? CodeMetricBand.Moderate : CodeMetricBand.Poor;
}

/// <summary>
/// When a row needs attention: a member whose complexity is at or above <see cref="Complexity"/>, or a member or type whose
/// maintainability index is below <see cref="Maintainability"/>. Kept per workspace.
/// </summary>
public sealed record CodeMetricThresholds(int Complexity = CodeMetricThresholds.DefaultComplexity, int Maintainability = CodeMetricThresholds.DefaultMaintainability)
{
    public const int DefaultComplexity = 15, DefaultMaintainability = 20;
    public const int MinimumComplexity = 2, MaximumComplexity = 500, MinimumMaintainability = 1, MaximumMaintainability = 100;

    /// <summary>The same thresholds inside the bounds the number boxes allow, for values read from a file.</summary>
    public CodeMetricThresholds Clamped() => new(Math.Clamp(Complexity, MinimumComplexity, MaximumComplexity),
        Math.Clamp(Maintainability, MinimumMaintainability, MaximumMaintainability));

    public bool TooComplex(CodeMetricNode node) => node.Level == CodeMetricLevel.Member && node.CyclomaticComplexity >= Complexity;
    public bool HardToMaintain(CodeMetricNode node) => node.Level is CodeMetricLevel.Member or CodeMetricLevel.Type && node.MaintainabilityIndex < Maintainability;
    public bool NeedsAttention(CodeMetricNode node) => TooComplex(node) || HardToMaintain(node);

    /// <summary>Why the row is marked, in words, or null when it is not.</summary>
    public string? Reason(CodeMetricNode node) => (TooComplex(node), HardToMaintain(node)) switch
    {
        (true, true) => $"Complexity {node.CyclomaticComplexity} is {Complexity} or more, and maintainability {node.MaintainabilityIndex} is below {Maintainability}",
        (true, false) => $"Complexity {node.CyclomaticComplexity} is {Complexity} or more",
        (false, true) => $"Maintainability {node.MaintainabilityIndex} is below {Maintainability}",
        _ => null
    };
}
