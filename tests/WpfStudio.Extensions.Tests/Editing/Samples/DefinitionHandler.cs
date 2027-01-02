using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Commanding;
using Microsoft.VisualStudio.Text.Editor.Commanding.Commands;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Goes to the start of the file as the definition of everything in its first line, and leaves the rest to others.
/// </summary>
[Export(typeof(ICommandHandler))]
[Name("Definition handler")]
[ContentType("text")]
internal sealed class DefinitionHandler : ICommandHandler<GoToDefinitionCommandArgs>
{
    /// <inheritdoc/>
    public string DisplayName => "Definition handler";

    /// <inheritdoc/>
    public CommandState GetCommandState(GoToDefinitionCommandArgs args) => CommandState.Available;

    /// <inheritdoc/>
    public bool ExecuteCommand(GoToDefinitionCommandArgs args, CommandExecutionContext executionContext)
    {
        var line = args.TextView.Caret.Position.BufferPosition.GetContainingLine();
        if (line.LineNumber > 0)
        {
            return false;
        }

        args.TextView.Caret.MoveTo(line.Start);

        return true;
    }
}
