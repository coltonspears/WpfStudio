using System.Runtime.CompilerServices;

namespace WpfStudio.Extensions.Host.Automation.Projects;

/// <summary>
/// The values that extensions keep with a solution or project. WpfStudio keeps them while it runs and writes none of them to the solution file.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class GlobalsAutomation(IAutomation automation) : AutomationObject(automation)
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.OrdinalIgnoreCase);

    public object VariableNames => _values.Keys.ToArray<object>();

    [IndexerName("VariableValue")]
    public object? this[string VariableName]
    {
        get => _values.GetValueOrDefault(VariableName);
        set => _values[VariableName] = value;
    }

    public bool get_VariableExists(string Name) => _values.ContainsKey(Name);

    public bool get_VariablePersists(string VariableName) => false;
}
