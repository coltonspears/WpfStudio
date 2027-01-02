using Microsoft.VisualStudio.Extensibility;

namespace WpfStudio.Extensions.Host.NewModel.Commands;

/// <summary>
/// What was active as a command started.
/// </summary>
/// <param name="extensibility">What the extension can use.</param>
/// <param name="values">What was active.</param>
internal sealed class ClientContext(VisualStudioExtensibility extensibility, IReadOnlyDictionary<string, string> values) : IClientContext
{
    /// <inheritdoc/>
    public VisualStudioExtensibility Extensibility => extensibility;

    /// <inheritdoc/>
    public string this[string category] => values.GetValueOrDefault(category[(category.LastIndexOf('.') + 1)..], "");
}
