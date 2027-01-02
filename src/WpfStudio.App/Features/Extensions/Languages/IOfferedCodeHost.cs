using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Languages;

namespace WpfStudio.App.Features.Extensions.Languages;

/// <summary>
/// What the language commands of extensions need of the window.
/// </summary>
public interface IOfferedCodeHost : IWorkbenchHost
{
    /// <summary>
    /// The file in front.
    /// </summary>
    EditorViewModel? ActiveDocument { get; }

    /// <summary>
    /// Goes to the first of some places and lists them when there are several.
    /// </summary>
    /// <param name="places">The places, at least one.</param>
    Task ShowDefinitionsAsync(IReadOnlyList<SourceLocation> places);

    /// <summary>
    /// Replaces the list of results.
    /// </summary>
    /// <param name="title">What the results are.</param>
    /// <param name="rows">The results.</param>
    void ShowResults(string title, IReadOnlyList<NavigationResult> rows);

    /// <summary>
    /// Asks for the new name of what stands at the caret.
    /// </summary>
    /// <param name="editor">The file.</param>
    /// <param name="currentName">The name it has.</param>
    /// <returns>The name, or null when the user gave none.</returns>
    Task<RenameAnswer?> AskForNameAsync(EditorViewModel editor, string currentName);

    /// <summary>
    /// Shows changes to files and makes them once they are accepted.
    /// </summary>
    /// <param name="title">What the changes do.</param>
    /// <param name="changes">The changes.</param>
    /// <returns>Whether they were made.</returns>
    Task<bool> ReviewAndApplyAsync(string title, WorkspaceEditResult changes);

    /// <summary>
    /// Makes the changes that format a file.
    /// </summary>
    /// <param name="editor">The file.</param>
    /// <param name="changes">The changes.</param>
    /// <param name="command">Whether the whole file or the selection was to be formatted.</param>
    Task ApplyFormattingAsync(EditorViewModel editor, WorkspaceEditResult changes, CodeCommand command);
}
