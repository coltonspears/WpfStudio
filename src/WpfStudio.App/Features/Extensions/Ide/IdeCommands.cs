using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Controls;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// WpfStudio's own commands, under the names that Visual Studio gives to the same ones.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="registry">The settings of extensions.</param>
/// <param name="messenger">Asks for a page of settings.</param>
public sealed class IdeCommands(ShellViewModel shell, IContributionRegistry registry, IMessenger messenger) : IIdeCommands
{
    private const string Settings = "Tools.Options";

    private readonly Dictionary<string, ICommand> _commands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["File.SaveSelectedItems"] = shell.SaveCommand,
        ["File.SaveAll"] = shell.SaveAllCommand,
        ["File.OpenProject"] = shell.OpenWorkspaceCommand,
        ["Build.BuildSolution"] = shell.BuildCommand,
        ["Build.RebuildSolution"] = shell.RebuildCommand,
        ["Build.CleanSolution"] = shell.CleanCommand,
        ["Debug.Start"] = shell.DebugCommand,
        ["Debug.StartWithoutDebugging"] = shell.RunCommand,
        ["Debug.StopDebugging"] = shell.Debugger.StopCommand,
        ["Debug.DetachAll"] = shell.Debugger.DetachCommand,
        ["Debug.Restart"] = shell.RestartDebuggingCommand,
        ["Debug.BreakAll"] = shell.Debugger.PauseCommand,
        ["Debug.StepInto"] = shell.Debugger.StepIntoCommand,
        ["Debug.StepOver"] = shell.Debugger.StepOverCommand,
        ["Debug.StepOut"] = shell.Debugger.StepOutCommand,
        ["Debug.RunToCursor"] = shell.RunToCursorCommand,
        ["Debug.ToggleBreakpoint"] = shell.Breakpoints.ToggleCommand,
        [Settings] = shell.OpenSettingsCommand,
        ["Edit.Copy"] = ApplicationCommands.Copy,
        ["Edit.Cut"] = ApplicationCommands.Cut,
        ["Edit.Paste"] = ApplicationCommands.Paste,
        ["Edit.Delete"] = ApplicationCommands.Delete,
        ["Edit.Undo"] = ApplicationCommands.Undo,
        ["Edit.Redo"] = ApplicationCommands.Redo,
        ["Edit.SelectAll"] = ApplicationCommands.SelectAll,
        ["Edit.Find"] = ApplicationCommands.Find,
        ["Edit.GoToDefinition"] = shell.GoToDefinitionCommand,
        ["Edit.FindAllReferences"] = shell.FindReferencesCommand,
        ["Edit.FormatDocument"] = shell.FormatCommand,
        ["Edit.FormatSelection"] = shell.FormatSelectionCommand,
        ["Refactor.Rename"] = shell.RenameSymbolCommand,
        ["Edit.CompleteWord"] = InEditor(shell, editor => editor.Completion.ShowOwn()),
        ["Edit.ListMembers"] = InEditor(shell, editor => editor.Completion.ShowOwn()),
        ["Edit.ParameterInfo"] = InEditor(shell, editor => editor.SignatureHelp.Trigger()),
        ["Edit.CommentSelection"] = InEditor(shell, editor => editor.SetLineComments(comment: true)),
        ["Edit.UncommentSelection"] = InEditor(shell, editor => editor.SetLineComments(comment: false)),
        ["View.QuickActions"] = InEditor(shell, editor => editor.ShowQuickActions())
    };

    /// <inheritdoc/>
    public bool CanRun(string name) =>
        name.Equals("File.OpenFile", StringComparison.OrdinalIgnoreCase)
        || (_commands.TryGetValue(name, out var command) && command.CanExecute(null));

    /// <inheritdoc/>
    public Task? RunAsync(string name, string? argument)
    {
        if (name.Equals("File.OpenFile", StringComparison.OrdinalIgnoreCase))
        {
            var file = argument?.Trim('"') ?? "";

            return File.Exists(file) ? shell.OpenDocumentAsync(file) : Task.FromException(new FileNotFoundException($"There is no file {file}.", file));
        }

        if (name.Equals(Settings, StringComparison.OrdinalIgnoreCase) && PageOf(argument) is { } page)
        {
            messenger.Send(new ShowOptionsPageMessage(page.Id));

            return Task.CompletedTask;
        }

        if (!_commands.TryGetValue(name, out var command))
        {
            return null;
        }

        if (!command.CanExecute(null))
        {
            return Task.CompletedTask;
        }

        if (command is IAsyncRelayCommand running)
        {
            return running.ExecuteAsync(null);
        }

        command.Execute(null);

        return Task.CompletedTask;
    }

    private static RelayCommand InEditor(ShellViewModel shell, Action<EditorSurface> run) => new(
        () =>
        {
            if (shell.ActiveDocument?.LeadingEditor is { } editor)
            {
                run(editor);
            }
        },
        () => shell.ActiveDocument?.LeadingEditor is not null);

    // Extensions name a page by its id, with or without braces, or by its category.
    private ContributedOptionsPage? PageOf(string? argument)
    {
        var wanted = argument?.Trim('"', '{', '}', ' ') ?? "";

        return registry.OptionsPages.FirstOrDefault(page => page.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            ?? registry.OptionsPages.FirstOrDefault(page => page.Category.Equals(wanted, StringComparison.OrdinalIgnoreCase));
    }
}
