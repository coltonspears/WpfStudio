using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.Extensibility.VSSdkCompatibility;

/// <summary>
/// Gets a part of the editor for a class of an extension.
/// </summary>
/// <typeparam name="TService">The part.</typeparam>
/// <typeparam name="TInterface">The interface to use of it.</typeparam>
public class MefInjection<TService, TInterface>
    where TService : class
    where TInterface : class
{
    public async Task<TInterface> GetServiceAsync()
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
        var model = (IComponentModel)ServiceProvider.GlobalProvider.GetService(typeof(SComponentModel));

        return model.GetService<TService>() as TInterface;
    }
}
