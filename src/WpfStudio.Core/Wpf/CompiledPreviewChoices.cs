namespace WpfStudio.Core.Wpf;

/// <summary>
/// What the designer's Compiled mode can be pointed at in one project, read from the WPF index: the views a build of
/// the project contains, by the class name their XAML declares, and the application XAML whose resources they use.
/// </summary>
public static class CompiledPreviewChoices
{
    /// <summary>
    /// The <c>x:Class</c> of every XAML root in the project that is a view: not the application, not a dictionary, and
    /// not a file without a class, which a build compiles to nothing that can be created.
    /// </summary>
    public static IReadOnlyList<string> ViewTypes(WpfIndexSnapshot index, IEnumerable<string> projectFiles)
    {
        var files = projectFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. index.Items.Where(item => IsRoot(item) && item.Kind is not ("Application" or "ResourceDictionary") && files.Contains(item.Path)
                && !item.Name.Equals(Path.GetFileName(item.Path), StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The project's application XAML files as the build names their compiled resource: relative to the project folder,
    /// with forward slashes, such as <c>App.xaml</c>. A file outside the project folder is left out, because its resource
    /// name comes from the project file and not from where it lies.
    /// </summary>
    public static IReadOnlyList<string> ApplicationResources(WpfIndexSnapshot index, IEnumerable<string> projectFiles, string projectDirectory)
    {
        var files = projectFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. index.Items.Where(item => IsRoot(item) && item.Kind == "Application" && files.Contains(item.Path))
            .Select(item => Path.GetRelativePath(projectDirectory, item.Path).Replace('\\', '/'))
            .Where(relative => !Path.IsPathRooted(relative) && !relative.Split('/').Contains(".."))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    // The index lists a file's root element first, at line 1 and without a resource key; a keyed or templated element can share that line.
    private static bool IsRoot(WpfItem item) => item.Line == 1 && item.Key is null && item.Kind is not ("Style" or "DataTemplate" or "ControlTemplate")
        && item.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
}
