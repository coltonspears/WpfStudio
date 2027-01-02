using System.ComponentModel.Composition;
using System.ComponentModel.Composition.Hosting;
using System.ComponentModel.Composition.Primitives;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Composition;

/// <summary>
/// The way from parts to the services of the window.
/// </summary>
/// <param name="items">The items of projects.</param>
internal sealed class ShellParts(IVsHierarchyItemManager items) : IPartSource
{
    /// <inheritdoc/>
    public IEnumerable<ComposablePartCatalog> Catalogs => [];

    /// <inheritdoc/>
    public void Add(CompositionBatch batch)
    {
        batch.AddExportedValue<SVsServiceProvider>(new PartsServiceProvider());
        batch.AddExportedValue(AttributedModelServices.GetContractName(typeof(SAsyncServiceProvider)), AsyncServiceProvider.GlobalProvider);
        batch.AddExportedValue(items);
        batch.AddExportedValue(ThreadHelper.JoinableTaskContext);
    }

    // The table of services itself can't be asked for here, because these parts are behind one of its services.
    private sealed class PartsServiceProvider : SVsServiceProvider
    {
        public object? GetService(Type serviceType) => ServiceProvider.GlobalProvider.GetService(serviceType);
    }
}
