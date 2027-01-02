namespace VSLangProj;

/// <summary>
/// A file of a C# or Visual Basic project.
/// </summary>
public interface VSProjectItem
{
    EnvDTE.Project ContainingProject { get; }

    EnvDTE.DTE DTE { get; }

    EnvDTE.ProjectItem ProjectItem { get; }

    void RunCustomTool();
}
