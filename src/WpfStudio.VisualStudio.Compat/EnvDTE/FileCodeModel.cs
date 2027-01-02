namespace EnvDTE;

/// <summary>
/// The classes and members of a file.
/// </summary>
public interface FileCodeModel
{
    DTE DTE { get; }

    ProjectItem Parent { get; }

    string Language { get; }

    CodeElements CodeElements { get; }
}
