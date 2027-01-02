using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.Bridge.Code;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensibility.Languages.Signatures;

namespace WpfStudio.App.Features.Extensions.Languages;

/// <summary>
/// Joins what all extensions know about the code in an editor.
/// </summary>
/// <param name="all">Everybody who knows something. They need the window, which needs this.</param>
/// <param name="messenger">Where failures go to.</param>
public sealed class CodeHelp(Lazy<CodeHelpers> all, IMessenger messenger) : ICodeHelp, ISessionPart
{
    private const string Owner = "Extensions";

    private CodeHelpers _helpers = CodeHelpers.None;

    /// <inheritdoc/>
    public void Begin() => _helpers = all.Value;

    /// <inheritdoc/>
    public bool BeginsList(CodePlace place, char typed) => _helpers.Completions.Any(helper => Ask(() => helper.Begins(place, typed), false));

    /// <inheritdoc/>
    public async Task<IReadOnlyList<CompletionOffer>> CompleteAsync(CodePlace place, char? typed, CancellationToken cancellationToken = default)
    {
        var offers = await Task.WhenAll(_helpers.Completions.Select(helper => OfferAsync(helper, place, typed, cancellationToken)));

        return [.. offers.OfType<CompletionOffer>()];
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<object>> DescribeAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        var texts = await Task.WhenAll(_helpers.Hovers.Select(helper => AskAsync(() => helper.DescribeAsync(place, cancellationToken), [])));

        return [.. texts.SelectMany(text => text)];
    }

    /// <inheritdoc/>
    public bool BeginsSignatures(CodePlace place, char typed) => _helpers.Signatures.Any(helper => Ask(() => helper.Begins(place, typed), false));

    /// <inheritdoc/>
    public Task<CallSignatures?> FindSignaturesAsync(CodePlace place, CancellationToken cancellationToken = default) =>
        FirstAsync(_helpers.Signatures, helper => helper.FindAsync(place, cancellationToken), found => found is { Signatures.Count: > 0 });

    /// <inheritdoc/>
    public async Task<CodeActionKind?> ProbeActionsAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        var kinds = await Task.WhenAll(_helpers.Actions.Select(helper => AskAsync(() => helper.ProbeAsync(place, cancellationToken), null)));

        // Null comes before every kind, and a fix before a refactoring.
        return kinds
            .Where(kind => kind is not null)
            .Order()
            .FirstOrDefault();
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<CodeAction>> FindActionsAsync(CodePlace place, CancellationToken cancellationToken = default)
    {
        var actions = await Task.WhenAll(_helpers.Actions.Select(helper => AskAsync(() => helper.FindAsync(place, cancellationToken), [])));

        return
        [
            .. actions
                .SelectMany(action => action)
                .OrderBy(action => action.Kind)
        ];
    }

    /// <inheritdoc/>
    public IReadOnlyList<CodeRegion> FindRegions(string path) => [.. _helpers.Regions.SelectMany(helper => Ask(() => helper.Find(path), []))];

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ElementLens>> FindLensesAsync(string path, IReadOnlyList<CodeElement> elements, CancellationToken cancellationToken = default)
    {
        var lenses = await Task.WhenAll(_helpers.Lenses.Select(helper => AskAsync(() => helper.FindAsync(path, elements, cancellationToken), [])));

        return [.. lenses.SelectMany(lens => lens)];
    }

    /// <inheritdoc/>
    public void Follow(ICodeHelpListener listener)
    {
        if (!messenger.IsRegistered<RegionsChangedMessage>(listener))
        {
            messenger.Register<RegionsChangedMessage>(listener);
            messenger.Register<FileTypesChangedMessage>(listener);
            messenger.Register<LensesChangedMessage>(listener);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<CodeLocation>> FindDefinitionsAsync(CodePlace place, CancellationToken cancellationToken = default) =>
        LocateAsync(helper => helper.FindDefinitionsAsync(place, cancellationToken));

    /// <inheritdoc/>
    public Task<IReadOnlyList<CodeLocation>> FindUsesAsync(CodePlace place, CancellationToken cancellationToken = default) =>
        LocateAsync(helper => helper.FindUsesAsync(place, cancellationToken));

    /// <inheritdoc/>
    public Task<IReadOnlyList<DocumentEdit>?> FormatAsync(CodePlace place, CancellationToken cancellationToken = default) =>
        FirstAsync(_helpers.Rewrites, helper => helper.FormatAsync(place, cancellationToken), edits => edits is not null);

    /// <inheritdoc/>
    public Task<IReadOnlyList<FileEdits>?> RenameAsync(CodePlace place, string name, CancellationToken cancellationToken = default) =>
        FirstAsync(_helpers.Rewrites, helper => helper.RenameAsync(place, name, cancellationToken), edits => edits is not null);

    /// <inheritdoc/>
    public bool SuggestsLines(string path) => _helpers.Suggesters.Any(suggester => Ask(() => suggester.Knows(path), false));

    /// <inheritdoc/>
    public Task<string?> SuggestLineAsync(LineBeingTyped line, CancellationToken cancellationToken = default) =>
        FirstAsync(
            _helpers.Suggesters.Where(suggester => Ask(() => suggester.Knows(line.Path), false)),
            suggester => suggester.SuggestAsync(line, cancellationToken),
            text => !string.IsNullOrEmpty(text));

    /// <inheritdoc/>
    public bool TryRun(string path, CodeCommand command) => _helpers.Commands.Any(helper => Ask(() => helper.TryRun(path, command), false));

    private async Task<CompletionOffer?> OfferAsync(ICompletionHelper helper, CodePlace place, char? typed, CancellationToken cancellationToken = default)
    {
        var search = AskAsync(() => helper.CompleteAsync(place, typed, cancellationToken), null);
        try
        {
            return await search.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _ = TurnDownAsync(search);

            return null;
        }
    }

    // Nobody waits for these entries any more, and whoever offers them has to hear it.
    private static async Task TurnDownAsync(Task<CompletionOffer?> search)
    {
        try
        {
            var late = await search;
            late?.Listener?.OnGone();
        }
        catch (OperationCanceledException)
        {
            // It stopped as it was told to.
        }
    }

    private async Task<IReadOnlyList<CodeLocation>> LocateAsync(Func<INavigationHelper, Task<IReadOnlyList<CodeLocation>>> find)
    {
        var places = await Task.WhenAll(_helpers.Navigation.Select(helper => AskAsync(() => find(helper), [])));

        return [.. places.SelectMany(place => place).Distinct()];
    }

    private async Task<TAnswer?> FirstAsync<THelper, TAnswer>(IEnumerable<THelper> helpers, Func<THelper, Task<TAnswer?>> ask, Func<TAnswer?, bool> isAnswer)
        where TAnswer : class
    {
        foreach (var helper in helpers)
        {
            var answer = await AskAsync(() => ask(helper), null);
            if (isAnswer(answer))
            {
                return answer;
            }
        }

        return null;
    }

    private TAnswer Ask<TAnswer>(Func<TAnswer> ask, TAnswer nothing)
    {
        try
        {
            return ask();
        }
        catch (Exception error)
        {
            messenger.Send(new ExtensionTroubleMessage(Owner, error));

            return nothing;
        }
    }

    private async Task<TAnswer> AskAsync<TAnswer>(Func<Task<TAnswer>> ask, TAnswer nothing)
    {
        try
        {
            return await ask();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            messenger.Send(new ExtensionTroubleMessage(Owner, error));

            return nothing;
        }
    }
}
