using Microsoft.VisualStudio.Extensibility;
using WpfStudio.Extensions.Host.Contexts;

namespace WpfStudio.Extensions.Host.NewModel.Commands;

/// <summary>
/// Notes what is active as a command starts.
/// </summary>
/// <param name="values">What is active.</param>
internal sealed class ClientContexts(ContextValues values)
{
    /// <summary>
    /// Takes a note. It is called on the UI thread.
    /// </summary>
    /// <param name="extensibility">What the extension can use.</param>
    public IClientContext Take(VisualStudioExtensibility extensibility) =>
        new ClientContext(extensibility, ContextValues.Names.ToDictionary(name => name, name => values.Read(name).FirstOrDefault() ?? "", StringComparer.OrdinalIgnoreCase));
}
