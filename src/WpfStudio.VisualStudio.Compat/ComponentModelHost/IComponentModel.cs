namespace Microsoft.VisualStudio.ComponentModelHost;

/// <summary>
/// Finds the editor's parts and those of extensions.
/// </summary>
public interface IComponentModel
{
    System.ComponentModel.Composition.Primitives.ComposablePartCatalog DefaultCatalog { get; }

    System.ComponentModel.Composition.Hosting.ExportProvider DefaultExportProvider { get; }

    System.ComponentModel.Composition.ICompositionService DefaultCompositionService { get; }

    System.ComponentModel.Composition.Primitives.ComposablePartCatalog GetCatalog(string catalogName);

    System.Collections.Generic.IEnumerable<T> GetExtensions<T>()
        where T : class;

    T GetService<T>()
        where T : class;
}
