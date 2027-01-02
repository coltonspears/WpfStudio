using System.IO;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Documents;

namespace WpfStudio.Extensions.Host.Contexts;

/// <summary>
/// What is active in the window, under the names that extensions of the newer model know.
/// </summary>
/// <param name="workspace">The Solution Explorer.</param>
/// <param name="running">The open files.</param>
internal sealed class ContextValues(IIdeWorkspace workspace, IRunningDocuments running)
{
    /// <summary>
    /// The selected file. The one being edited counts as selected while nothing is selected in the Solution Explorer.
    /// </summary>
    public string? Selected => workspace.SelectedPath ?? Edited;

    /// <summary>
    /// The file being edited.
    /// </summary>
    public string? Edited => running.Active?.Document.Path;

    /// <summary>
    /// The names of all values.
    /// </summary>
    public static IReadOnlyList<string> Names { get; } = ["ActiveEditorContentType", "ActiveEditorFileName", "ActiveSelectionFileName", "ActiveSelectionPath", "ActiveSelectionUri"];

    /// <summary>
    /// Everything that a name stands for now, the most exact first. Empty when there is nothing.
    /// </summary>
    /// <param name="name">The name.</param>
    public IReadOnlyList<string> Read(string name) => name.ToUpperInvariant() switch
    {
        "ACTIVEEDITORCONTENTTYPE" => Edited is { } path ? [.. ContentKinds.Of(path)] : [],
        "ACTIVEEDITORFILENAME"    => Edited is { } path ? [Path.GetFileName(path)] : [],
        "ACTIVESELECTIONFILENAME" => Selected is { } path ? [Path.GetFileName(path)] : [],
        "ACTIVESELECTIONPATH"     => Selected is { } path ? [path] : [],
        "ACTIVESELECTIONURI"      => Selected is { } path ? [new Uri(path).AbsoluteUri] : [],
        _                         => []
    };
}
