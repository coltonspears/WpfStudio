using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Extensibility.Hosting;
using Microsoft.VisualStudio.RpcContracts.Documents;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Editing.Adapters;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Host.NewModel.Editors;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.NewModel.Documents;

/// <summary>
/// The open files for extensions.
/// </summary>
/// <param name="documents">WpfStudio's files.</param>
/// <param name="views">The editors that show them.</param>
/// <param name="troubles">Hears of what goes wrong.</param>
/// <param name="messenger">Tells what happens to files.</param>
internal sealed class DocumentFeatures(IIdeDocuments documents, Lazy<ITextViews> views, ITroubles troubles, IMessenger messenger) : IDocumentServices
{
    // A file's editor is only there once the window has drawn it.
    private const int MostLooks = 60;

    private static readonly TimeSpan s_betweenLooks = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan s_patience = TimeSpan.FromMilliseconds(100);

    private readonly List<DocumentSubscription> _subscriptions = [];

    /// <inheritdoc/>
    public async Task<IReadOnlyList<DocumentSnapshot>> GetOpenAsync(CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        return [.. documents.Open.Select(Describe)];
    }

    /// <inheritdoc/>
    public async Task<DocumentSnapshot> OpenAsync(Uri file, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        return await documents.OpenAsync(file.LocalPath) is { } document
            ? Describe(document)
            : throw new System.IO.FileNotFoundException($"{file.LocalPath} can't be opened.", file.LocalPath);
    }

    /// <inheritdoc/>
    public async Task SaveAsync(Uri file, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        if (documents.Find(file.LocalPath) is { } document)
        {
            await documents.SaveAsync(document);
        }
    }

    /// <inheritdoc/>
    public async Task SaveAllAsync(CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        foreach (var document in documents.Open.Where(document => document.IsDirty).ToList())
        {
            await documents.SaveAsync(document);
        }
    }

    /// <inheritdoc/>
    public async Task CloseAsync(Uri file, SaveDocumentOption option, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        if (documents.Find(file.LocalPath) is { } document)
        {
            await documents.CloseAsync(document, option switch
            {
                SaveDocumentOption.NoSave      => UnsavedText.Drop,
                SaveDocumentOption.SaveIfDirty => UnsavedText.Save,
                _                              => UnsavedText.Ask
            });
        }
    }

    /// <inheritdoc/>
    public async Task<ITextDocumentSnapshot?> ReadTextAsync(Uri file, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        for (var look = 0; look < MostLooks && documents.Find(file.LocalPath) is not null; look++)
        {
            if (views.Value.Of(file.LocalPath).OfType<TextViewAdapter>().FirstOrDefault()?.View is { } view)
            {
                return DocumentText.Of(view.Text);
            }

            await Task.Delay(s_betweenLooks, cancellationToken);
        }

        return null;
    }

    /// <inheritdoc/>
    public Task<IDisposable> SubscribeAsync(IDocumentEventsListener listener, string? filter, CancellationToken cancellationToken = default)
    {
        var pattern = string.IsNullOrEmpty(filter) ? null : new Regex(filter, RegexOptions.IgnoreCase, s_patience);
        var work = new SerialWork(Owners.Of(listener.GetType().Assembly) ?? listener.GetType().Name, troubles);
        var subscription = new DocumentSubscription(listener, pattern, work, messenger, ended => _subscriptions.Remove(ended));

        // The messenger doesn't keep its listeners alive, and an extension may drop what it gets back.
        _subscriptions.Add(subscription);

        return Task.FromResult<IDisposable>(subscription);
    }

    private static DocumentSnapshot Describe(IIdeDocument document) => new(new Uri(document.Path), document.IsDirty, document.IsReadOnly);
}
