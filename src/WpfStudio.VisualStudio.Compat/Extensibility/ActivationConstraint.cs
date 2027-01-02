using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// When something of an extension is there.
/// </summary>
public abstract class ActivationConstraint : IEquatable<ActivationConstraint>
{
    public static ActivationConstraint ClientContext(ClientContextKey key, string regexPattern) => new Term($"Context.{key}:{regexPattern}");

    public static ActivationConstraint SolutionState(SolutionState state) => state switch
    {
        Extensibility.SolutionState.NoSolution      => UIContext(VSConstants.UICONTEXT.NoSolution_guid),
        Extensibility.SolutionState.Exists          => UIContext(VSConstants.UICONTEXT.SolutionExists_guid),
        Extensibility.SolutionState.FullyLoaded     => UIContext(VSConstants.UICONTEXT.SolutionExistsAndFullyLoaded_guid),
        Extensibility.SolutionState.SingleProject   => UIContext(VSConstants.UICONTEXT.SolutionHasSingleProject_guid),
        Extensibility.SolutionState.MultipleProject => UIContext(VSConstants.UICONTEXT.SolutionHasMultipleProjects_guid),
        Extensibility.SolutionState.Building        => UIContext(VSConstants.UICONTEXT.SolutionBuilding_guid),
        _                                           => And(SolutionState(Extensibility.SolutionState.FullyLoaded), !SolutionState(Extensibility.SolutionState.SingleProject), !SolutionState(Extensibility.SolutionState.MultipleProject))
    };

    public static ActivationConstraint EditorContentType(string contentType) => new Term($"ActiveEditorContentType:{contentType}");

    public static ActivationConstraint ActiveProjectCapability(ProjectCapability capability) => new Term($"ActiveProjectCapability:{capability}");

    public static ActivationConstraint SolutionHasProjectCapability(ProjectCapability capability) => new Term($"SolutionHasProjectCapability:{capability}");

    public static ActivationConstraint ActiveProjectFlavor(Guid flavor) => new Term($"ActiveProjectFlavor:{flavor:D}");

    public static ActivationConstraint SolutionHasProjectFlavor(Guid flavor) => new Term($"SolutionHasProjectFlavor:{flavor:D}");

    public static ActivationConstraint ActiveProjectBuildProperty(string property, string regexPattern) => new Term($"ActiveProjectBuildProperty:{property}={regexPattern}");

    public static ActivationConstraint SolutionHasProjectBuildProperty(string property, string regexPattern) => new Term($"SolutionHasProjectBuildProperty:{property}={regexPattern}");

    public static ActivationConstraint UIContext(Guid context) => new Term($"{context:D}");

    [Support(ApiSupport.Unsupported, "Never holds.")]
    public static ActivationConstraint ProjectAddedItem(string regexPattern) => new Term($"ProjectAddedItem:{regexPattern}");

    [Support(ApiSupport.Unsupported, "Never holds, because WpfStudio has no such switches.")]
    public static ActivationConstraint FeatureFlag(string featureFlagName) => new Term($"FeatureFlag:{featureFlagName}");

    public static ActivationConstraint And(params ActivationConstraint[] constraints) => new All(constraints);

    public static ActivationConstraint Or(params ActivationConstraint[] constraints) => new Any(constraints);

    public static ActivationConstraint Not(ActivationConstraint constraint) => new None(constraint);

    public static ActivationConstraint operator &(ActivationConstraint a, ActivationConstraint b) => And(a, b);

    public static ActivationConstraint operator |(ActivationConstraint a, ActivationConstraint b) => Or(a, b);

    public static ActivationConstraint operator !(ActivationConstraint a) => Not(a);

    public bool Equals(ActivationConstraint other) => other is not null && ToString() == other.ToString();

    public override bool Equals(object obj) => obj is ActivationConstraint other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    /// <summary>
    /// What it asks about.
    /// </summary>
    internal abstract IEnumerable<string> Terms { get; }

    /// <summary>
    /// Whether it holds now.
    /// </summary>
    /// <param name="holds">Says it of each term.</param>
    internal abstract bool IsMet(Func<string, bool> holds);

    private sealed class Term(string text) : ActivationConstraint
    {
        internal override IEnumerable<string> Terms => [text];

        public override string ToString() => text;

        internal override bool IsMet(Func<string, bool> holds) => holds(text);
    }

    private sealed class All(ActivationConstraint[] parts) : ActivationConstraint
    {
        internal override IEnumerable<string> Terms => parts.SelectMany(part => part.Terms);

        public override string ToString() => $"({string.Join<ActivationConstraint>(" & ", parts)})";

        internal override bool IsMet(Func<string, bool> holds) => parts.All(part => part.IsMet(holds));
    }

    private sealed class Any(ActivationConstraint[] parts) : ActivationConstraint
    {
        internal override IEnumerable<string> Terms => parts.SelectMany(part => part.Terms);

        public override string ToString() => $"({string.Join<ActivationConstraint>(" | ", parts)})";

        internal override bool IsMet(Func<string, bool> holds) => parts.Any(part => part.IsMet(holds));
    }

    private sealed class None(ActivationConstraint part) : ActivationConstraint
    {
        internal override IEnumerable<string> Terms => part.Terms;

        public override string ToString() => $"!{part}";

        internal override bool IsMet(Func<string, bool> holds) => !part.IsMet(holds);
    }
}
