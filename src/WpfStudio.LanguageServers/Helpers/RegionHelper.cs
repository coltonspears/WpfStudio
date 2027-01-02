using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Sessions;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// Asks servers what can be folded, each time they have heard of a change.
/// </summary>
internal sealed class RegionHelper : ObservableRecipient, IRegionHelper, IRecipient<TextSentMessage>, IRecipient<DocumentChangedMessage>
{
    private readonly Dictionary<string, FoundRegions> _found = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="messenger">Tells of changes.</param>
    public RegionHelper(IMessenger messenger)
        : base(messenger) => IsActive = true;

    /// <inheritdoc/>
    public IReadOnlyList<CodeRegion> Find(string path) => _found.GetValueOrDefault(path)?.Move() ?? [];

    /// <inheritdoc/>
    public void Receive(TextSentMessage message)
    {
        if (message.Known.Server.Abilities.Has(Ability.Folding))
        {
            _ = AskAsync(message.Known);
        }
    }

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        if (message.Change == DocumentChange.Closed)
        {
            _found.Remove(message.Document.Path);
        }
    }

    private async Task AskAsync(KnownText known)
    {
        var text = known.Text;
        var answer = await known.Server.AskAsync("textDocument/foldingRange", new
        {
            TextDocument = text.Reference
        });

        // A later version has been sent meanwhile, and its answer is on the way.
        if (!ReferenceEquals(known.Server.Texts.Find(text.Document.Path), text))
        {
            return;
        }

        _found[text.Document.Path] = new FoundRegions(text,
        [
            .. Json
                .ReadAll<FoldEntry>(answer)
                .Select(entry => RegionOf(text.Lines, entry))
                .Where(region => region.End > region.Start)
        ]);
        Messenger.Send(new RegionsChangedMessage(text.Document.Path));
    }

    private static CodeRegion RegionOf(TextLines lines, FoldEntry entry) => new(
        lines.OffsetAt(new CodePosition(entry.StartLine, entry.StartCharacter ?? int.MaxValue)),
        lines.OffsetAt(new CodePosition(entry.EndLine, entry.EndCharacter ?? int.MaxValue)),
        entry.CollapsedText ?? "...");
}
