using Newtonsoft.Json.Linq;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Sessions;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// An entry that a server offers.
/// </summary>
/// <param name="asked">The word it is for.</param>
/// <param name="raw">The entry as the server wrote it.</param>
/// <param name="entry">The entry.</param>
internal sealed class CompletionItem(AskedPlace asked, JObject raw, CompletionEntry entry) : ICompletionItem
{
    private const int Snippet = 2;

    private CompletionEntry? _full;

    /// <inheritdoc/>
    public string Text { get; } = entry.Label.Trim() + entry.LabelDetails?.Detail;

    /// <inheritdoc/>
    public string FilterText => entry.FilterText ?? entry.Label;

    /// <inheritdoc/>
    public string? Note => entry.LabelDetails?.Description ?? entry.Detail;

    /// <inheritdoc/>
    public string? Kind => EntryKinds.NameOf(entry.Kind);

    /// <inheritdoc/>
    public ContributedIcon? Icon => null;

    /// <inheritdoc/>
    public bool IsPreferred => entry.Preselect;

    /// <summary>
    /// What decides about its place in the list.
    /// </summary>
    public string Order => entry.SortText ?? entry.Label;

    /// <inheritdoc/>
    public bool IsTakenBy(char typed) => entry.CommitCharacters.Contains(typed.ToString());

    /// <inheritdoc/>
    public async Task<object?> DescribeAsync(CancellationToken cancellationToken = default)
    {
        var full = await CompleteAsync(cancellationToken);
        var text = Markup.Read(full.Documentation);
        if (full.Detail is not { } detail)
        {
            return text;
        }

        return text switch
        {
            null                  => detail,
            MarkdownText markdown => new MarkdownText($"```\n{detail}\n```\n\n{markdown.Source}"),
            _                     => $"{detail}{Environment.NewLine}{Environment.NewLine}{text}"
        };
    }

    /// <inheritdoc/>
    public async Task<CompletionChange> AcceptAsync(int start, int length, char? typed, CancellationToken cancellationToken = default)
    {
        var full = await CompleteAsync(cancellationToken);
        var grown = length - asked.Length;

        return new CompletionChange([WordChange(full, start, length), .. full.AdditionalTextEdits.Select(edit => Moved(asked.Known.Text.EditOf(edit), grown))]);
    }

    private DocumentEdit WordChange(CompletionEntry full, int start, int length)
    {
        var change = full.TextEdit ?? entry.TextEdit;
        var text = change?.NewText ?? full.InsertText ?? entry.InsertText ?? entry.Label;
        var written = full.InsertTextFormat == Snippet ? SnippetText.Flatten(text) : text;
        if ((change?.Range ?? change?.Insert) is not { } range)
        {
            return new DocumentEdit(start, length, written);
        }

        // The server's place is that of the word when it was asked for. More may have been typed since.
        var lines = asked.Known.Text.Lines;
        var before = asked.Start - lines.OffsetAt(range.Start);
        var after = lines.OffsetAt(range.End) - asked.End;

        return new DocumentEdit(start - before, Math.Max(0, before + length + after), written);
    }

    private DocumentEdit Moved(DocumentEdit edit, int grown) => edit.Start >= asked.End ? edit with { Start = edit.Start + grown } : edit;

    private async Task<CompletionEntry> CompleteAsync(CancellationToken cancellationToken = default)
    {
        if (_full is not null || !asked.Known.Server.Abilities.Resolves(Ability.Completion))
        {
            return _full ??= entry;
        }

        var answer = await asked.Known.Server.AskAsync("completionItem/resolve", raw, cancellationToken);

        return _full = Json.Read<CompletionEntry>(answer) ?? entry;
    }
}
