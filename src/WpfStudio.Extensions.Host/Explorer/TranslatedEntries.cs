using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Explorer.Search;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// What Visual Studio extensions add to Solution Explorer.
/// </summary>
internal sealed class TranslatedEntries : ObservableRecipient, IExplorerEntries, IRecipient<TreeProvidersChangedMessage>, IRecipient<SolutionChangedMessage>, IRecipient<ProjectFilesChangedMessage>
{
    private readonly IRowItems _rows;
    private readonly EntryWorkshop _workshop;
    private readonly EntrySearch _search;
    private readonly ConditionalWeakTable<IVsHierarchyItem, ItemLists> _lists = [];

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="rows">Finds the items of the solution.</param>
    /// <param name="workshop">Makes entries.</param>
    /// <param name="search">Searches in them.</param>
    /// <param name="messenger">Tells when other extensions take part.</param>
    public TranslatedEntries(IRowItems rows, EntryWorkshop workshop, EntrySearch search, IMessenger messenger)
        : base(messenger)
    {
        _rows = rows;
        _workshop = workshop;
        _search = search;
        IsActive = true;
    }

    /// <inheritdoc/>
    public IReadOnlyList<IEntryList> EntriesBelow(ExplorerItem item)
    {
        // Without a part for the tree nothing has to be looked up.
        if (_workshop.Providers.Active.Count == 0 || _rows.ItemOf(item) is not { IsDisposed: false } found)
        {
            return [];
        }

        return _lists.GetValue(found, made => new ItemLists(made, _workshop)).All;
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<FoundEntry>> FindAsync(string text, CancellationToken cancellationToken = default) => _search.FindAsync(text, cancellationToken);

    /// <inheritdoc/>
    public void Receive(TreeProvidersChangedMessage message)
    {
        foreach (var (_, lists) in _lists)
        {
            lists.Renew();
        }

        _workshop.Renew();
        Messenger.Send(new ExplorerEntriesChangedMessage());
    }

    /// <inheritdoc/>
    public void Receive(SolutionChangedMessage message) => TellSoon();

    /// <inheritdoc/>
    public void Receive(ProjectFilesChangedMessage message) => TellSoon();

    // The tree can show new rows before their items are known here, and then got nothing for them. Others still have to hear the same news.
    private void TellSoon()
    {
        if (_workshop.Providers.Active.Count > 0)
        {
            _workshop.Later(() => Messenger.Send(new ExplorerEntriesChangedMessage()));
        }
    }
}
