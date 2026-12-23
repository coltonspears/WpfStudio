namespace WpfStudio.Core.Wpf.Usage;

/// <summary>
/// The view or control a script is about. Two of them can have one name, such as the MainWindow of two projects, and
/// each keeps files of its own.
/// </summary>
/// <param name="View">The view's path, or that of the view a control was shown from, relative to the folder that has docs/controls.</param>
/// <param name="Control">The control's full type name; null for a view.</param>
/// <param name="Project">The folder of its project, relative to the same folder; "" is that folder itself.</param>
public sealed record UsageOwner(string Name, string View, string? Control, string Project)
{
    public static UsageOwner Of(string root, string name, string viewPath, string? control, string projectDirectory)
    {
        string project = Relative(root, projectDirectory);
        return new(name, Relative(root, viewPath), control, project == "." ? "" : project);
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>The name of its folder when another view or control has the plain one.</summary>
    internal string LongName => Control ?? (Path.GetDirectoryName(View) is { Length: > 0 } folder ? $"{Name}-{folder}" : Name + "-view");

    /// <summary>Whether a script is about this. One that was written by hand and names no view is.</summary>
    /// <param name="root">The folder that has docs/controls. A script whose view is no longer there belongs to a view that was moved.</param>
    internal bool Owns(UsageScript script, string root)
    {
        if (script.View is not { Length: > 0 } view) return true;
        if (script.Control is not null && Control is not null) return script.Control == Control;
        // One was made of the view and the other of the control it declares: the same thing when they are in one project.
        if (script.Control is not null || Control is not null) return Project.Length == 0 || view.StartsWith(Project + "/", StringComparison.OrdinalIgnoreCase);
        return view.Equals(View, StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(root, view));
    }
}
