namespace EnvDTE;

/// <summary>
/// Values that are kept with a solution or project.
/// </summary>
public interface Globals
{
    DTE DTE { get; }

    object Parent { get; }

    object VariableNames { get; }

    // The name that compiled extensions ask for.
    [System.Runtime.CompilerServices.IndexerName("VariableValue")]
    object this[string VariableName] { get; set; }

    bool get_VariablePersists(string VariableName);

    void set_VariablePersists(string VariableName, bool value);

    bool get_VariableExists(string Name);
}
