using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensions.Host.Editing.Views;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Editing.Languages.Actions;

/// <summary>
/// Tells extensions about WpfStudio's light bulb. It shows by itself, so they can open its menu but have no bulb of their own.
/// </summary>
[Export(typeof(ILightBulbBroker))]
[Export(typeof(ILightBulbBroker2))]
internal sealed class LightBulbBroker : ILightBulbBroker2
{
    /// <summary>
    /// Finds corrections.
    /// </summary>
    [Import]
    public required GuestActions Actions { get; init; }

    /// <summary>
    /// Opens WpfStudio's menu.
    /// </summary>
    [Import]
    public required CommandRouter Router { get; init; }

    /// <inheritdoc/>
    public bool IsLightBulbSessionActive(ITextView textView) => false;

    /// <inheritdoc/>
    public ILightBulbSession? GetSession(ITextView textView) => null;

    /// <inheritdoc/>
    public Task<bool> HasSuggestedActionsAsync(ISuggestedActionCategorySet requestedActionCategories, ITextView textView, CancellationToken cancellationToken = default) =>
        HasAnyAsync(textView, textView.Caret.Position.BufferPosition.GetContainingLine().Extent, cancellationToken);

    /// <inheritdoc/>
    public Task<bool> HasSuggestedActionsAsync(
        ISuggestedActionCategorySet requestedActionCategories,
        ITextView textView,
        ITrackingPoint triggerPoint,
        ITrackingSpan triggerSpan,
        CancellationToken cancellationToken = default) => HasAnyAsync(textView, triggerSpan.GetSpan(textView.TextSnapshot), cancellationToken);

    /// <inheritdoc/>
    public async Task<ISuggestedActionCategorySet> GetSuggestedActionCategoriesAsync(
        ISuggestedActionCategorySet requestedActionCategories,
        ITextView textView,
        CancellationToken cancellationToken = default) =>
        SetOf(await ProbeAsync(textView, textView.Caret.Position.BufferPosition.GetContainingLine().Extent, cancellationToken));

    /// <inheritdoc/>
    public async Task<ISuggestedActionCategorySet> GetSuggestedActionCategoriesAsync(
        ISuggestedActionCategorySet requestedActionCategories,
        ITextView textView,
        ITrackingPoint triggerPoint,
        ITrackingSpan trackingSpan,
        CancellationToken cancellationToken = default) => SetOf(await ProbeAsync(textView, trackingSpan.GetSpan(textView.TextSnapshot), cancellationToken));

    /// <inheritdoc/>
    public bool CanCreateSession(ISuggestedActionCategorySet requestedActionCategories, ITextView textView) => false;

    /// <inheritdoc/>
    public bool CanCreateSession(ISuggestedActionCategorySet requestedActionCategories, ITextView textView, ITrackingPoint triggerPoint) => false;

    /// <inheritdoc/>
    public ILightBulbSession? CreateSession(ISuggestedActionCategorySet requestedActionCategories, ITextView textView) => null;

    /// <inheritdoc/>
    public ILightBulbSession? CreateSession(
        ISuggestedActionCategorySet requestedActionCategories,
        ITextView textView,
        ITrackingPoint triggerPoint,
        ITrackingSpan triggerSpan,
        bool trackMouse) => null;

    /// <inheritdoc/>
    public ILightBulbSession? CreateSession(
        ISuggestedActionCategorySet requestedActionCategories,
        ITextView textView,
        ISuggestedActionCategorySet applicableCategories) => null;

    /// <inheritdoc/>
    public ILightBulbSession? CreateSession(
        ISuggestedActionCategorySet requestedActionCategories,
        ITextView textView,
        ITrackingPoint triggerPoint,
        ITrackingSpan trackingSpan,
        ISuggestedActionCategorySet applicableCategories,
        bool trackMouse) => null;

    /// <inheritdoc/>
    public bool TryExpandSession(ISuggestedActionCategorySet requestedActionCategories, ITextView textView) => Router.RunByName("View.QuickActions", argument: null);

    /// <inheritdoc/>
    public bool TryExpandSession(
        ISuggestedActionCategorySet requestedActionCategories,
        ITextView textView,
        ITrackingPoint triggerPoint,
        ITrackingSpan triggerSpan,
        bool trackMouse) => TryExpandSession(requestedActionCategories, textView);

    /// <inheritdoc/>
    public void DismissSession(ITextView textView)
    {
        // There is no bulb of an extension to take away.
    }

    /// <inheritdoc/>
    public bool IsSupportedContentType(IContentType contentType) => Actions.Languages.Actions.Any(part => part.Metadata.Kinds.Any(contentType.IsOfType));

    /// <inheritdoc/>
    public IEnumerable<ISuggestedActionsSource> GetSuggestedActionsSources(ITextView textView, ITextBuffer buffer) =>
        textView is EditorView view && ReferenceEquals(view.TextBuffer, buffer) ? Actions.SourcesOf(view) : [];

    private async Task<bool> HasAnyAsync(ITextView textView, SnapshotSpan range, CancellationToken cancellationToken = default) =>
        await ProbeAsync(textView, range, cancellationToken) is not null;

    private async Task<CodeActionKind?> ProbeAsync(ITextView textView, SnapshotSpan range, CancellationToken cancellationToken = default) =>
        textView is EditorView view ? await Actions.ProbeAsync(view, range, cancellationToken) : null;

    private ISuggestedActionCategorySet SetOf(CodeActionKind? kind) => kind switch
    {
        CodeActionKind.Fix         => Actions.Categories.AllCodeFixes,
        CodeActionKind.Refactoring => Actions.Categories.AllRefactorings,
        _                          => Actions.Categories.CreateSuggestedActionCategorySet()
    };
}
