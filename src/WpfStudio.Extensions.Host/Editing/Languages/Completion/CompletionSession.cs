using System.Collections.Immutable;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Completion;

/// <summary>
/// A list of WpfStudio, as extensions know lists.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="parts">What it takes.</param>
/// <param name="start">How it begins.</param>
internal sealed class CompletionSession(EditorView view, GuestCompletions parts, SessionStart start) : IAsyncCompletionSession, ICompletionListener
{
    private IReadOnlyList<GuestItem> _items = [];
    private IShownCompletion? _list;

    /// <inheritdoc/>
    public event EventHandler<CompletionItemEventArgs>? ItemCommitted;

    /// <inheritdoc/>
    public event EventHandler? Dismissed;

    /// <inheritdoc/>
    public event EventHandler<ComputedCompletionItemsEventArgs>? ItemsUpdated;

    /// <summary>
    /// How it began.
    /// </summary>
    public SessionStart Start => start;

    /// <summary>
    /// Whether the entries are on the screen.
    /// </summary>
    public bool IsShown => _list is not null;

    /// <inheritdoc/>
    public PropertyCollection Properties { get; } = new();

    /// <inheritdoc/>
    public ITextView TextView => view;

    /// <inheritdoc/>
    public ITrackingSpan ApplicableToSpan { get; } = start.Span.Snapshot.CreateTrackingSpan(start.Span, SpanTrackingMode.EdgeInclusive);

    /// <inheritdoc/>
    public bool IsDismissed { get; private set; }

    /// <summary>
    /// Collects the entries.
    /// </summary>
    /// <param name="cancellationToken">Stops the search.</param>
    public async Task<IReadOnlyList<GuestItem>> FindAsync(CancellationToken cancellationToken = default)
    {
        var guard = parts.Guests.Guard;
        var searches = start.Sources.Select(source => Task.Run(
            () => guard.CallExtensionPointAsync(source, () => source.GetCompletionContextAsync(this, start.Trigger, start.Location, start.Span, cancellationToken), CompletionContext.Empty),
            cancellationToken));
        var found = await Task.WhenAll(searches);
        _items =
        [
            .. found
                .Where(context => context is not null)
                .SelectMany(context => context.Items)
                .OrderBy(item => item.SortText, StringComparer.OrdinalIgnoreCase)
                .Select(item => new GuestItem(item, this, parts))
        ];

        return _items;
    }

    /// <summary>
    /// Puts an entry into the text.
    /// </summary>
    /// <param name="item">The entry.</param>
    /// <param name="typed">The character that took it. Null for Tab, Enter and a click.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public CompletionChange Accept(CompletionItem item, char? typed, CancellationToken cancellationToken = default)
    {
        var guard = parts.Guests.Guard;
        var span = ApplicableToSpan.GetSpan(view.TextSnapshot);
        foreach (var manager in start.Commits)
        {
            var result = guard.CallExtensionPoint(
                manager,
                () => manager.TryCommit(this, view.TextBuffer, item, typed ?? '\t', cancellationToken),
                CommitResult.Unhandled);
            if (!result.IsHandled && !result.Behavior.HasFlag(CommitBehavior.CancelCommit))
            {
                continue;
            }

            guard.RaiseEvent(this, ItemCommitted, new CompletionItemEventArgs(item));

            return new CompletionChange([])
            {
                HasTypedCharacter = result.Behavior.HasFlag(CommitBehavior.SuppressFurtherTypeCharCommandHandlers)
            };
        }

        guard.RaiseEvent(this, ItemCommitted, new CompletionItemEventArgs(item));

        return new CompletionChange([new(span.Start, span.Length, item.InsertText)]);
    }

    /// <inheritdoc/>
    public bool ShouldCommit(char typedChar, SnapshotPoint triggerLocation, CancellationToken token = default) =>
        start.Commits.Any(manager => parts.Guests.Guard.CallExtensionPoint(
            manager,
            () => manager.PotentialCommitCharacters.Contains(typedChar) && manager.ShouldCommitCompletion(this, triggerLocation, typedChar, token),
            false));

    /// <inheritdoc/>
    public CommitBehavior Commit(char typedChar, CancellationToken token = default)
    {
        _list?.Accept();

        return CommitBehavior.None;
    }

    /// <inheritdoc/>
    public bool CommitIfUnique(CancellationToken token = default)
    {
        if (_items.Count != 1)
        {
            return false;
        }

        _list?.Accept();

        return true;
    }

    /// <inheritdoc/>
    public ComputedCompletionItems GetComputedItems(CancellationToken token = default) =>
        new([.. _items.Select(item => item.Item)], suggestionItem: null, (_list?.Selected as GuestItem)?.Item, suggestionItemSelected: false, usesSoftSelection: false);

    /// <inheritdoc/>
    public void OpenOrUpdate(CompletionTrigger trigger, SnapshotPoint triggerLocation, CancellationToken token = default)
    {
        // The list follows what is typed by itself.
    }

    /// <inheritdoc/>
    public void Dismiss()
    {
        if (IsDismissed)
        {
            return;
        }

        IsDismissed = true;
        _list?.Close();
        _list = null;
        parts.Guests.Guard.RaiseEvent(this, Dismissed);
    }

    /// <inheritdoc/>
    public void OnShown(IShownCompletion list)
    {
        _list = list;
        parts.Guests.Guard.RaiseEvent(this, ItemsUpdated, new ComputedCompletionItemsEventArgs(GetComputedItems(CancellationToken.None)));
    }

    /// <inheritdoc/>
    public void OnGone() => Dismiss();
}
