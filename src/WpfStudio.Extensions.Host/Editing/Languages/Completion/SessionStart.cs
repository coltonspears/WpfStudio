using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;

namespace WpfStudio.Extensions.Host.Editing.Languages.Completion;

/// <summary>
/// How a list begins.
/// </summary>
/// <param name="Trigger">Why it opens.</param>
/// <param name="Location">The place of the caret.</param>
/// <param name="Span">The text that an entry replaces.</param>
/// <param name="Sources">Those that find entries.</param>
/// <param name="Commits">Those that put entries into the text.</param>
internal sealed record SessionStart(
    CompletionTrigger Trigger,
    SnapshotPoint Location,
    SnapshotSpan Span,
    IReadOnlyList<IAsyncCompletionSource> Sources,
    IReadOnlyList<IAsyncCompletionCommitManager> Commits);
