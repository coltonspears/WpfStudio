using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// What the IDE tells about.
/// </summary>
public interface Events2 : Events
{
    new SolutionEvents SolutionEvents { get; }

    new BuildEvents BuildEvents { get; }

    new SelectionEvents SelectionEvents { get; }

    new ProjectItemsEvents SolutionItemsEvents { get; }

    new ProjectItemsEvents MiscFilesEvents { get; }

    new DebuggerEvents DebuggerEvents { get; }

    new DTEEvents DTEEvents { get; }

    new CommandEvents get_CommandEvents(string Guid = "{00000000-0000-0000-0000-000000000000}", int ID = 0);

    new WindowEvents get_WindowEvents(Window WindowFilter = null);

    new DocumentEvents get_DocumentEvents(Document Document = null);

    new TextEditorEvents get_TextEditorEvents(TextDocument TextDocumentFilter = null);

    new object GetObject(string Name);

    ProjectItemsEvents ProjectItemsEvents { get; }

    ProjectsEvents ProjectsEvents { get; }

    WindowVisibilityEvents get_WindowVisibilityEvents(Window WindowFilter = null);
}
