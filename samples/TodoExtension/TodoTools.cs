using System.Windows;
using WpfStudio.Extensibility;
using WpfStudio.Extensibility.Ide.Documents;

namespace TodoExtension;

/// <summary>
/// What coding agents can ask the extension.
/// </summary>
/// <param name="documents">The open files.</param>
/// <param name="finder">Finds the comments.</param>
public sealed class TodoTools(IIdeDocuments documents, ITodoFinder finder)
{
    /// <summary>
    /// Lists the comments of the open files.
    /// </summary>
    [AgentTool("list_todos", "Lists the TODO comments of the files that are open in the editor, with edits that aren't saved.")]
    public async Task<IReadOnlyList<Todo>> ListAsync() =>
        // Agents call on a background thread, and the open files belong to the window's.
        await Application.Current.Dispatcher.InvokeAsync(() => documents.Open.SelectMany(document => finder.Find(document.Path, document.Text)).ToList());
}
