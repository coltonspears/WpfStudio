using System.Windows;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensions.Host.Explorer;

namespace WpfStudio.Extensions.Host.Editing.Languages.Completion;

/// <summary>
/// An entry that an extension puts into a list.
/// </summary>
/// <param name="item">The entry.</param>
/// <param name="session">The list.</param>
/// <param name="parts">What it takes.</param>
internal sealed class GuestItem(CompletionItem item, CompletionSession session, GuestCompletions parts) : ICompletionItem
{
    /// <summary>
    /// The entry as the extension knows it.
    /// </summary>
    public CompletionItem Item => item;

    /// <inheritdoc/>
    public string Text => item.DisplayText;

    /// <inheritdoc/>
    public string FilterText => item.FilterText;

    /// <inheritdoc/>
    public string? Note => string.IsNullOrEmpty(item.Suffix) ? null : item.Suffix;

    /// <inheritdoc/>
    public string? Kind => OwnImages.KindOf(Picture);

    /// <inheritdoc/>
    public ContributedIcon? Icon => Kind is null ? EntryPictures.Of(Picture) : null;

    /// <inheritdoc/>
    public bool IsPreferred => false;

    private ImageMoniker Picture => item.Icon is { ImageId: var picture }
        ? new ImageMoniker
        {
            Guid = picture.Guid,
            Id = picture.Id
        }
        : default;

    /// <inheritdoc/>
    public bool IsTakenBy(char typed) =>
        session.ShouldCommit(typed, session.TextView.Caret.Position.BufferPosition, CancellationToken.None);

    /// <inheritdoc/>
    public async Task<object?> DescribeAsync(CancellationToken cancellationToken = default)
    {
        var description = await parts.Guests.Guard.CallExtensionPointAsync<object?>(
            item.Source,
            () => item.Source.GetDescriptionAsync(session, item, cancellationToken),
            null);

        return description is null or string ? description : parts.Elements.CreateViewElement<UIElement>(session.TextView, description);
    }

    /// <inheritdoc/>
    public Task<CompletionChange> AcceptAsync(int start, int length, char? typed, CancellationToken cancellationToken = default) =>
        Task.FromResult(session.Accept(item, typed, cancellationToken));
}
