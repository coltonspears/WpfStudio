using System.ComponentModel.Design;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensions.Host.Editing.Commands;
using WpfStudio.Extensions.Host.Editing.Sessions;

namespace WpfStudio.Extensions.Host.Editing.Languages;

/// <summary>
/// Offers WpfStudio's commands about code to extensions that do them themselves.
/// </summary>
/// <param name="sessions">The editors that extensions have something to do with.</param>
internal sealed class CommandHelper(IOpenSessions sessions) : ICommandHelper
{
    /// <inheritdoc/>
    public bool TryRun(string path, CodeCommand command) => sessions.Find(path) is { } session && IdsOf(command).Any(session.Chain.TryRun);

    private static IReadOnlyList<CommandID> IdsOf(CodeCommand command) => command switch
    {
        CodeCommand.GoToDefinition  => [EditorCommands.GoToDefinition],
        CodeCommand.FindReferences  => [EditorCommands.FindReferences],
        CodeCommand.FormatDocument  => [EditorCommands.FormatDocument],
        CodeCommand.FormatSelection => [EditorCommands.FormatSelection],
        CodeCommand.Rename          => [EditorCommands.Rename],
        CodeCommand.Comment         => [EditorCommands.Comment, EditorCommands.CommentOlder],
        CodeCommand.Uncomment       => [EditorCommands.Uncomment, EditorCommands.UncommentOlder],
        CodeCommand.Complete        => [EditorCommands.Complete, EditorCommands.ShowMembers],
        CodeCommand.ShowParameters  => [EditorCommands.ShowParameters],
        _                           => []
    };
}
