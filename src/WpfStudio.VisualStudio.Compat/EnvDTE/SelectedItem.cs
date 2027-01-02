namespace EnvDTE;

/// <summary>
/// A selected project or file.
/// </summary>
public interface SelectedItem
{
    SelectedItems Collection { get; }

    DTE DTE { get; }

    Project Project { get; }

    ProjectItem ProjectItem { get; }

    string Name { get; }

    short InfoCount { get; }
}
