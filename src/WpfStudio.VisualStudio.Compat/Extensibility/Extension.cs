using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// An extension with commands, tool windows and others.
/// </summary>
public abstract class Extension : ExtensionCore, IVisualStudioContributionClass
{
    protected override void InitializeServices(IServiceCollection serviceCollection)
    {
        base.InitializeServices(serviceCollection);
    }
}
