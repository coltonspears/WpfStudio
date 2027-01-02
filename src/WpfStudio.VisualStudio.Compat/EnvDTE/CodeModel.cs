namespace EnvDTE;

/// <summary>
/// The classes and members of a project.
/// </summary>
public interface CodeModel
{
    DTE DTE { get; }

    Project Parent { get; }

    string Language { get; }

    CodeElements CodeElements { get; }
}
