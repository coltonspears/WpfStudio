using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using EnvDTE80;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// The events of the automation model. Its members are those of <see cref="Events2"/> that work.
/// An extension must hold on to the object it gets, as in Visual Studio; here it also lives as long as the model.
/// </summary>
internal sealed class EventsAutomation
{
    private readonly TextDocumentHappenings _text = new();
    private readonly CommandHappenings _commands = new();
    private readonly PaneHappenings _panes = new();

    /// <summary>
    /// Creates the objects that raise the events.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="messenger">Tells of what happens.</param>
    public EventsAutomation(IAutomation automation, IMessenger messenger)
    {
        var items = new ProjectItemHappenings(automation, messenger);
        SolutionEvents = new SolutionHappenings(automation);
        BuildEvents = new BuildHappenings(automation, messenger);
        SelectionEvents = new SelectionHappenings(messenger);
        DTEEvents = new DteHappenings(messenger);
        DebuggerEvents = new DebuggerHappenings(messenger);
        ProjectItemsEvents = items;
        ProjectsEvents = new ProjectHappenings(automation);
        Documents = new DocumentHappenings(automation, messenger);
        Windows = new WindowHappenings(automation, messenger);
        SolutionItemsEvents = items;
    }

    public SolutionEvents SolutionEvents { get; }

    public BuildEvents BuildEvents { get; }

    public SelectionEvents SelectionEvents { get; }

    public DTEEvents DTEEvents { get; }

    public DebuggerEvents DebuggerEvents { get; }

    public ProjectItemsEvents ProjectItemsEvents { get; }

    public ProjectItemsEvents SolutionItemsEvents { get; }

    public ProjectItemsEvents MiscFilesEvents => PartialObject.Of<ProjectItemsEvents>(new object());

    public ProjectsEvents ProjectsEvents { get; }

    private DocumentHappenings Documents { get; }

    private WindowHappenings Windows { get; }

    public DocumentEvents get_DocumentEvents(Document? Document = null) => Document is null ? Documents : Documents.Of(Document);

    public WindowEvents get_WindowEvents(Window? WindowFilter = null) => Windows;

    // These never happen yet; an extension that waits for them works otherwise.
    public TextEditorEvents get_TextEditorEvents(TextDocument? TextDocumentFilter = null) => PartialObject.Of<TextEditorEvents>(_text);

    public CommandEvents get_CommandEvents(string Guid = "{00000000-0000-0000-0000-000000000000}", int ID = 0) => PartialObject.Of<CommandEvents>(_commands);

    public WindowVisibilityEvents get_WindowVisibilityEvents(Window? WindowFilter = null) => PartialObject.Of<WindowVisibilityEvents>(_panes);

    private sealed class TextDocumentHappenings;

    private sealed class CommandHappenings;

    private sealed class PaneHappenings;
}
