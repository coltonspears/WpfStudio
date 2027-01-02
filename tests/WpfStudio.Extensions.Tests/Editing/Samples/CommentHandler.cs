using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Commanding;
using Microsoft.VisualStudio.Text.Editor.Commanding.Commands;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Begins the line after a comment with slashes too, in the newer way of handling commands.
/// </summary>
[Export(typeof(ICommandHandler))]
[Name("Comment handler")]
[ContentType("CSharp")]
internal sealed class CommentHandler : IChainedCommandHandler<ReturnKeyCommandArgs>
{
    /// <inheritdoc/>
    public string DisplayName => "Comment handler";

    /// <inheritdoc/>
    public CommandState GetCommandState(ReturnKeyCommandArgs args, Func<CommandState> nextCommandHandler) => nextCommandHandler();

    /// <inheritdoc/>
    public void ExecuteCommand(ReturnKeyCommandArgs args, Action nextCommandHandler, CommandExecutionContext executionContext)
    {
        var view = args.TextView;
        var isComment = view.Caret.Position.BufferPosition.GetContainingLine().GetText().TrimStart().StartsWith("//", StringComparison.Ordinal);
        nextCommandHandler();
        if (isComment)
        {
            view.TextBuffer.Insert(view.Caret.Position.BufferPosition, "// ");
        }
    }
}
