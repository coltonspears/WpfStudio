namespace EnvDTE;

/// <summary>
/// What the IDE tells about.
/// </summary>
public interface Events
{
    SolutionEvents SolutionEvents { get; }

    BuildEvents BuildEvents { get; }

    SelectionEvents SelectionEvents { get; }

    ProjectItemsEvents SolutionItemsEvents { get; }

    ProjectItemsEvents MiscFilesEvents { get; }

    DebuggerEvents DebuggerEvents { get; }

    DTEEvents DTEEvents { get; }

    CommandEvents get_CommandEvents(string Guid = "{00000000-0000-0000-0000-000000000000}", int ID = 0);

    WindowEvents get_WindowEvents(Window WindowFilter = null);

    DocumentEvents get_DocumentEvents(Document Document = null);

    TextEditorEvents get_TextEditorEvents(TextDocument TextDocumentFilter = null);

    object GetObject(string Name);
}
