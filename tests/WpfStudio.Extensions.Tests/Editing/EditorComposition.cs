using System.ComponentModel.Composition;
using System.ComponentModel.Composition.Hosting;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Threading;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Host;
using WpfStudio.Extensions.Host.Editing;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// The editor's parts without the rest of the host, for tests that don't show an editor.
/// </summary>
internal sealed class EditorComposition : IDisposable
{
    private readonly CompositionContainer _container;

    /// <summary>
    /// Puts the parts together.
    /// </summary>
    /// <param name="more">Parts of the test.</param>
    public EditorComposition(params IEnumerable<Type> more)
    {
        var ide = new RecordingIde();
        var messenger = new WeakReferenceMessenger();
        var router = new CommandRouter(new ContributionRegistry(messenger), ide, messenger);
        var parts = new EditorParts(ide, new MemoryWorkspace("", messenger), new NoDocuments(), new NoProjects(), router, new PriorityCommands(), new NoServers(), new ExtensionFiles(messenger), new PlainMaker(), new Troubles(messenger), messenger);
        _container = new CompositionContainer(new AggregateCatalog([.. parts.Catalogs, new TypeCatalog(more)]), CompositionOptions.IsThreadSafe);
        var batch = new CompositionBatch();
        batch.AddExportedValue(new JoinableTaskContext());
        parts.Add(batch);
        _container.Compose(batch);
    }

    /// <summary>
    /// Finds a part.
    /// </summary>
    /// <typeparam name="T">What it is exported as.</typeparam>
    public T Get<T>() => _container.GetExportedValue<T>() ?? throw new InvalidOperationException($"{typeof(T).Name} is nothing.");

    /// <inheritdoc/>
    public void Dispose() => _container.Dispose();
}
