using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Actions;

/// <summary>
/// The corrections that extensions have for the code.
/// </summary>
[Export]
internal sealed class GuestActions
{
    /// <summary>
    /// The parts of extensions that find them.
    /// </summary>
    [Import]
    public required LanguageGuests Languages { get; init; }

    /// <summary>
    /// Makes parts of extensions for an editor.
    /// </summary>
    [Import]
    public required ViewGuests Guests { get; init; }

    /// <summary>
    /// The kinds of corrections.
    /// </summary>
    [Import]
    public required ISuggestedActionCategoryRegistryService2 Categories { get; init; }

    private IGuardedOperations Guard => Guests.Guard;

    /// <summary>
    /// Those that find corrections in an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    public IReadOnlyList<ISuggestedActionsSource> SourcesOf(EditorView view) => view.Properties.GetOrCreateSingletonProperty(typeof(GuestActions), () => Make(view));

    /// <summary>
    /// Whether there is any correction.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="range">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The more important kind that there is. Null when there is none.</returns>
    public async Task<CodeActionKind?> ProbeAsync(EditorView view, SnapshotSpan range, CancellationToken cancellationToken = default)
    {
        CodeActionKind? found = null;
        foreach (var source in SourcesOf(view))
        {
            var kind = await Guard.CallExtensionPointAsync(source, () => ProbeAsync(source, range, cancellationToken), null);
            if (kind == CodeActionKind.Fix)
            {
                return kind;
            }

            found ??= kind;
        }

        return found;
    }

    /// <summary>
    /// Finds the corrections.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="range">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public async Task<IReadOnlyList<CodeAction>> FindAsync(EditorView view, SnapshotSpan range, CancellationToken cancellationToken = default)
    {
        List<SuggestedActionSet> sets = [];
        foreach (var source in SourcesOf(view))
        {
            // Extensions count on being asked whether they have any first.
            if (await Guard.CallExtensionPointAsync(source, () => source.HasSuggestedActionsAsync(Categories.Any, range, cancellationToken), false))
            {
                sets.AddRange(Guard.CallExtensionPoint(source, () => source.GetSuggestedActions(Categories.Any, range, cancellationToken), null) ?? []);
            }
        }

        List<CodeAction> actions = [];
        foreach (var set in sets.Where(set => set is not null).OrderByDescending(set => set.Priority))
        {
            actions.AddRange(await TranslateAsync(set, cancellationToken));
        }

        return actions;
    }

    private async Task<IReadOnlyList<CodeAction>> TranslateAsync(SuggestedActionSet set, CancellationToken cancellationToken = default)
    {
        var kind = IsFix(set.CategoryName) ? CodeActionKind.Fix : CodeActionKind.Refactoring;
        List<CodeAction> actions = [];
        foreach (var action in set.Actions)
        {
            List<CodeAction> variants = [];
            if (action.HasActionSets)
            {
                var more = await Guard.CallExtensionPointAsync(action, () => action.GetActionSetsAsync(cancellationToken), null);
                foreach (var inner in more ?? [])
                {
                    variants.AddRange(await TranslateAsync(inner, cancellationToken));
                }
            }

            actions.Add(new CodeAction(action.DisplayText, kind, token => RunAsync(action, token))
            {
                Variants = variants
            });
        }

        return actions;
    }

    private Task RunAsync(ISuggestedAction action, CancellationToken cancellationToken = default)
    {
        Guard.CallExtensionPoint(action, () => action.Invoke(cancellationToken));

        return Task.CompletedTask;
    }

    private async Task<CodeActionKind?> ProbeAsync(ISuggestedActionsSource source, SnapshotSpan range, CancellationToken cancellationToken = default)
    {
        if (source is ISuggestedActionsSource2 exact)
        {
            return await exact.GetSuggestedActionCategoriesAsync(Categories.Any, range, cancellationToken) is { } kinds && kinds.Any()
                ? kinds.Any(IsFix) ? CodeActionKind.Fix : CodeActionKind.Refactoring
                : null;
        }

        return await source.HasSuggestedActionsAsync(Categories.Any, range, cancellationToken) ? CodeActionKind.Fix : null;
    }

    private bool IsFix(string category) => Categories.GetCategory(category)?.IsOfCategory(PredefinedSuggestedActionCategoryNames.Refactoring) != true;

    private IReadOnlyList<ISuggestedActionsSource> Make(EditorView view)
    {
        var sources = Guests.Make(Languages.Actions, view, provider => provider.CreateSuggestedActionsSource(view, view.TextBuffer));
        view.Closed += (_, _) =>
        {
            foreach (var source in sources)
            {
                Guard.CallExtensionPoint(source, source.Dispose);
            }
        };

        return sources;
    }
}
