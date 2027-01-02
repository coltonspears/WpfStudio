using System.ComponentModel.Composition;
using System.ComponentModel.Composition.Hosting;
using System.ComponentModel.Composition.Primitives;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.ComponentModelHost;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.Composition;

/// <summary>
/// Puts together the parts of extensions with those of WpfStudio, by the rules of the Managed Extensibility Framework.
/// </summary>
/// <param name="sources">WpfStudio's own parts.</param>
/// <param name="messenger">Tells when a part can't be used.</param>
internal sealed class ExtensionComposition(IEnumerable<IPartSource> sources, IMessenger messenger) : IComponentModel, IExtensionParts, IDisposable
{
    // Extensions also export parts for the window as a whole, which are only made when something asks for them.
    private static readonly string[] s_editorNames = ["Microsoft.VisualStudio.Text.", "Microsoft.VisualStudio.Commanding.", "Microsoft.VisualStudio.Editor.", "Microsoft.VisualStudio.Language.", "Microsoft.VisualStudio.Utilities."];

    private readonly Lock _gate = new();
    private readonly List<PendingParts> _pending = [];
    private readonly HashSet<string> _contracts = [];
    private readonly AggregateCatalog _catalog = new();
    private CompositionContainer? _container;
    private IReadOnlyList<ExportDefinition> _given = [];
    private bool _hasBegun;

    /// <inheritdoc/>
    public ComposablePartCatalog DefaultCatalog => _catalog;

    /// <inheritdoc/>
    public ExportProvider DefaultExportProvider => Container;

    /// <inheritdoc/>
    public ICompositionService DefaultCompositionService => Container;

    private CompositionContainer Container
    {
        get
        {
            lock (_gate)
            {
                foreach (var parts in _pending)
                {
                    _catalog.Catalogs.Add(new TypeCatalog(Load(parts)));
                }

                _pending.Clear();
                _container ??= Compose();

                return _container;
            }
        }
    }

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, ExtensionLoadContext context)
    {
        if (extension.Parts.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            // What has been put together stays as it is: an editor in use can't get another margin or command.
            if (_container is null)
            {
                _pending.Add(new PendingParts(extension, context));
                _contracts.UnionWith(extension.Parts.SelectMany(part => part.Contracts));
            }
            else
            {
                messenger.Send(new PartsLateMessage(extension.Manifest.DisplayName));
            }
        }

        TellOfParts();
    }

    /// <inheritdoc/>
    public void Begin()
    {
        _hasBegun = true;
        TellOfParts();
    }

    /// <inheritdoc/>
    public ComposablePartCatalog GetCatalog(string catalogName) => _catalog;

    /// <inheritdoc/>
    public IEnumerable<T> GetExtensions<T>()
        where T : class => Container.GetExportedValues<T>();

    /// <inheritdoc/>
    public T GetService<T>()
        where T : class => Container.GetExportedValue<T>() ?? throw new InvalidOperationException($"{typeof(T).Name} is exported as nothing.");

    /// <inheritdoc/>
    public void Dispose()
    {
        _container?.Dispose();
        _catalog.Dispose();
    }

    /// <summary>
    /// Whether an extension has a part of some kind. Loads nothing.
    /// </summary>
    /// <param name="kind">What the part is exported as.</param>
    public bool Exports(Type kind)
    {
        lock (_gate)
        {
            return _contracts.Contains(AttributedModelServices.GetContractName(kind));
        }
    }

    /// <summary>
    /// Loads the libraries of the parts that were added, so that asking for one is quick afterwards.
    /// </summary>
    public void Prepare() => _ = Container.Catalog?.Parts.Count();

    /// <summary>
    /// The parts that are left out, because something that they need isn't there.
    /// </summary>
    public IReadOnlyList<PartFault> FindFaults()
    {
        _ = Container;

        return PartFaults.Find(_catalog.Parts, _given);
    }

    private void TellOfParts()
    {
        // Also when a part was already asked for, which reads in everything that waits.
        if (_hasBegun && _contracts.Count > 0)
        {
            messenger.Send(new PartsAddedMessage());
        }

        if (_hasBegun && _pending.Any(parts => parts.Extension.Parts.Any(part => part.Contracts.Any(IsForEditors))))
        {
            messenger.Send(new EditorPartsAddedMessage());
        }
    }

    private static bool IsForEditors(string contract) => s_editorNames.Any(name => contract.StartsWith(name, StringComparison.Ordinal));

    private CompositionContainer Compose()
    {
        var container = new CompositionContainer(_catalog, CompositionOptions.IsThreadSafe);
        var batch = new CompositionBatch();
        foreach (var source in sources)
        {
            foreach (var catalog in source.Catalogs)
            {
                _catalog.Catalogs.Add(catalog);
            }

            source.Add(batch);
        }

        _given = [.. batch.PartsToAdd.SelectMany(part => part.ExportDefinitions)];
        container.Compose(batch);

        return container;
    }

    private List<Type> Load(PendingParts parts)
    {
        var types = new List<Type>();
        foreach (var part in parts.Extension.Parts.DistinctBy(part => (part.Library, part.Type)))
        {
            try
            {
                types.Add(parts.Context.LoadOwn(Path.GetFileName(part.Library)).GetType(part.Type, throwOnError: true) ?? typeof(object));
            }
            catch (Exception error) when (error is TypeLoadException or IOException or BadImageFormatException or ReflectionTypeLoadException)
            {
                // One part that needs something WpfStudio hasn't must not take the others with it.
                messenger.Send(new ExtensionTroubleMessage(parts.Extension.Manifest.Id, error));
            }
        }

        return types;
    }

    private sealed record PendingParts(ExtensionIndex Extension, ExtensionLoadContext Context);
}
