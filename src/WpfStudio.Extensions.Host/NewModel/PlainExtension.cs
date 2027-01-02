using Microsoft.VisualStudio.Extensibility;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// Stands for an extension that has no class for itself.
/// </summary>
internal sealed class PlainExtension : ExtensionCore
{
    /// <inheritdoc/>
    public override ExtensionConfiguration ExtensionConfiguration { get; } = new();
}
