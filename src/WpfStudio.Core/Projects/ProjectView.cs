namespace WpfStudio.Core.Projects;

/// <summary>
/// Which of a solution's projects Solution Explorer shows, and which it keeps at the top. It changes only what is listed:
/// every project stays loaded, built and searched. Paths compare without regard to case.
/// </summary>
/// <remarks>
/// At most one of three things narrows the list: <see cref="Focused"/> names the only projects shown, <see cref="OnlyPinned"/>
/// shows the pinned ones, and otherwise <see cref="Hidden"/> names the ones left out. A project added to the solution later
/// therefore shows up by itself unless the user chose to see only certain projects.
/// </remarks>
public sealed record ProjectView
{
    /// <summary>Every project shown and none pinned.</summary>
    public static ProjectView Everything { get; } = new();

    /// <summary>Projects listed before the others.</summary>
    public IReadOnlyList<string> Pinned { get; init => field = value ?? []; } = [];
    /// <summary>Projects left out of the list.</summary>
    public IReadOnlyList<string> Hidden { get; init => field = value ?? []; } = [];
    /// <summary>The only projects shown; empty when the list is not focused.</summary>
    public IReadOnlyList<string> Focused { get; init => field = value ?? []; } = [];
    /// <summary>Shows the pinned projects and no others.</summary>
    public bool OnlyPinned { get; init; }

    public bool IsPinned(string path) => Has(Pinned, path);

    /// <summary>Whether the list shows the project at <paramref name="path"/>.</summary>
    public bool IsShown(string path) =>
        Focused.Count > 0 ? Has(Focused, path)
        : OnlyPinned ? IsPinned(path)
        : !Has(Hidden, path);

    /// <summary>Whether any of <paramref name="projects"/> is left out.</summary>
    public bool Narrows(IEnumerable<string> projects) => projects.Any(path => !IsShown(path));

    /// <summary>
    /// The view as it applies to the projects the solution has now. A saved view can name projects that another branch
    /// does not have; what is left of it must still show something, so a view that would hide every project shows them all.
    /// </summary>
    public ProjectView For(IReadOnlyCollection<string> projects) =>
        projects.Count == 0 || projects.Any(IsShown) ? this : this with { Focused = [], OnlyPinned = false, Hidden = [] };

    public ProjectView Pin(string path) => IsPinned(path) ? this : this with { Pinned = [.. Pinned, path] };

    /// <summary>Unpins a project. Unpinning the last one also ends showing only pinned projects, which would show nothing.</summary>
    public ProjectView Unpin(string path)
    {
        var pinned = Without(Pinned, path);
        return this with { Pinned = pinned, OnlyPinned = OnlyPinned && pinned.Count > 0 };
    }

    /// <summary>Shows only <paramref name="projects"/>.</summary>
    public ProjectView FocusOn(IEnumerable<string> projects) =>
        this with { Focused = [.. projects.Distinct(StringComparer.OrdinalIgnoreCase)], OnlyPinned = false };

    /// <summary>Shows only the pinned projects, or everything not hidden again.</summary>
    public ProjectView ShowOnlyPinned(bool only) => this with { Focused = [], OnlyPinned = only && Pinned.Count > 0 };

    /// <summary>Shows every project. Pinned projects stay pinned.</summary>
    public ProjectView ShowAll() => this with { Focused = [], OnlyPinned = false, Hidden = [] };

    /// <summary>
    /// Shows or leaves out one project. While only certain projects are shown, it joins or leaves them;
    /// otherwise it is taken off or put on the list of hidden ones.
    /// </summary>
    /// <param name="projects">The solution's projects, which say what is shown now.</param>
    public ProjectView Show(string path, bool shown, IEnumerable<string> projects)
    {
        if (IsShown(path) == shown)
            return this;
        if (Focused.Count == 0 && !OnlyPinned)
            return this with { Hidden = shown ? Without(Hidden, path) : [.. Hidden, path] };
        var now = projects.Where(IsShown);
        return FocusOn(shown ? now.Append(path) : now.Where(project => !Same(project, path)));
    }

    private static bool Has(IReadOnlyList<string> paths, string path) => paths.Contains(path, StringComparer.OrdinalIgnoreCase);
    private static bool Same(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);
    private static IReadOnlyList<string> Without(IReadOnlyList<string> paths, string path) => [.. paths.Where(item => !Same(item, path))];
}
