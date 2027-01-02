using System.Collections;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// Puts what extensions add into Solution Explorer.
/// </summary>
public sealed partial class AddedEntries : ObservableRecipient, IAddedEntries, ISessionPart, IRecipient<ExplorerEntriesChangedMessage>
{
    // Someone who types on needs no answer for what they had typed.
    private static readonly TimeSpan s_pause = TimeSpan.FromMilliseconds(200);

    private readonly ShellViewModel _shell;
    private readonly Lazy<IEnumerable<IExplorerEntries>> _sources;
    private readonly RowWorkshop _workshop;
    private readonly ConditionalWeakTable<ExplorerNode, NodeRows> _rows = [];
    private CancellationTokenSource _searching = new();
    private FoundRows? _found;

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="shell">The window.</param>
    /// <param name="sources">What extensions add. They need the window, which is made first.</param>
    /// <param name="messenger">Tells when extensions have other entries, and is told when they fail.</param>
    public AddedEntries(ShellViewModel shell, Lazy<IEnumerable<IExplorerEntries>> sources, IMessenger messenger)
        : base(messenger)
    {
        _shell = shell;
        _sources = sources;
        _workshop = new RowWorkshop(messenger);
    }

    /// <inheritdoc/>
    [ObservableProperty]
    public partial int Generation { get; private set; }

    /// <inheritdoc/>
    public void Begin()
    {
        // Those that extensions come to are made here, before the extensions are told to begin.
        _ = _sources.Value;
        IsActive = true;
        _shell.Explorer.Added = this;
    }

    /// <inheritdoc/>
    public IEnumerable RowsOf(ExplorerNode node)
    {
        if (_found is not null)
        {
            return _found.Below(node) as IEnumerable ?? node.Children;
        }

        List<IEntryList> lists = ItemOf(node) is { } item ? [.. _sources.Value.SelectMany(source => _workshop.Try(source, () => source.EntriesBelow(item), []))] : [];
        if (lists.Count == 0)
        {
            return node.Children;
        }

        if (!_rows.TryGetValue(node, out var rows) || !rows.IsOf(lists))
        {
            rows = new NodeRows(node, lists, _workshop);
            _rows.AddOrUpdate(node, rows);
        }

        if (node.IsExpanded)
        {
            rows.Open();
        }

        return rows.Rows;
    }

    /// <inheritdoc/>
    public void Open(ExplorerNode node)
    {
        if (_rows.TryGetValue(node, out var rows))
        {
            rows.Open();
        }
    }

    /// <inheritdoc/>
    public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.WhenAll(_workshop.Entries.Select(entry => RefreshAsync(entry, cancellationToken)));

    /// <inheritdoc/>
    public async Task<bool> SearchAsync(string text)
    {
        _searching.Cancel();
        _searching = new CancellationTokenSource();
        _found = new FoundRows([], _workshop);
        var ending = _searching.Token;
        try
        {
            await Task.Delay(s_pause, ending);
            var found = await Task.WhenAll(_sources.Value.Select(source => FindAsync(source, text, ending)));
            ending.ThrowIfCancellationRequested();
            _found = new FoundRows([.. found.SelectMany(entries => entries)], _workshop);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        Generation++;

        return _found.HasAny;
    }

    /// <inheritdoc/>
    public void EndSearch()
    {
        _searching.Cancel();
        _found = null;
        Generation++;
    }

    /// <inheritdoc/>
    public bool HasFoundIn(string? projectPath) => _found?.HasAnyIn(projectPath) == true;

    /// <inheritdoc/>
    public void Receive(ExplorerEntriesChangedMessage message) => Generation++;

    private static ExplorerItem? ItemOf(ExplorerNode node) => node switch
    {
        { IsSolution: true }                                       => new ExplorerItem(ExplorerItemKind.Solution, node.Path),
        { IsLoadedProject: true }                                  => new ExplorerItem(ExplorerItemKind.Project, node.Path, node.Path),
        { Kind: ExplorerNodeKind.Folder, ProjectPath.Length: > 0 } => new ExplorerItem(ExplorerItemKind.Folder, node.Path, node.ProjectPath),
        { Kind: ExplorerNodeKind.File, ProjectPath.Length: > 0 }   => new ExplorerItem(ExplorerItemKind.File, node.Path, node.ProjectPath),
        _                                                          => null
    };

    private async Task RefreshAsync(ExplorerEntry entry, CancellationToken cancellationToken = default)
    {
        try
        {
            await entry.RefreshAsync(cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _workshop.Tell(entry, error);
        }
    }

    private async Task<IReadOnlyList<FoundEntry>> FindAsync(IExplorerEntries source, string text, CancellationToken cancellationToken = default)
    {
        try
        {
            return await source.FindAsync(text, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _workshop.Tell(source, error);

            return [];
        }
    }
}
