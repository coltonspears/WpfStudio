using System.IO;
using EnvDTE;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Automation.Panes;
using WpfStudio.Extensions.Host.Documents;

namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// An open file in the automation model. Its members are those of <see cref="Document"/> that work.
/// </summary>
internal sealed class DocumentAutomation : AutomationObject
{
    private readonly RunningDocument _running;
    private readonly TextDocumentAutomation _text;

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="running">The open file.</param>
    public DocumentAutomation(IAutomation automation, RunningDocument running)
        : base(automation)
    {
        _running = running;
        _text = new TextDocumentAutomation(automation, running);
        Interface = PartialObject.Of<Document>(this);
        ActiveWindow = PartialObject.Of<EnvDTE80.Window2>(new DocumentWindowAutomation(automation, running));
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public Document Interface { get; }

    // The kind of every document that is shown as text.
    public string Kind => "{8E7B96A8-E33D-11D0-A6D5-00C04FB67F6A}";

    public string FullName => _running.Document.Path;

    public string Name => System.IO.Path.GetFileName(FullName);

    public string Path => System.IO.Path.GetDirectoryName(FullName) + System.IO.Path.DirectorySeparatorChar;

    public string Language => _running.Document.Language;

    public bool ReadOnly => _running.Document.IsReadOnly;

    public bool Saved => !_running.Document.IsDirty;

    public EnvDTE.Documents Collection => DTE.Documents;

    public Window ActiveWindow { get; }

    public ProjectItem? ProjectItem => Automation.ItemAt(FullName);

    public object Selection => _text.Selection;

    public object? Object(string ModelKind = "") => ModelKind.Length == 0 || ModelKind.Equals("TextDocument", StringComparison.OrdinalIgnoreCase) ? _text.Interface : null;

    public void Activate() => _running.Frame.Show();

    public void Close(vsSaveChanges Save = vsSaveChanges.vsSaveChangesPrompt) => UiWait.For(() => Automation.Ide.Documents.CloseAsync(_running.Document, UnsavedOf(Save)));

    public vsSaveStatus Save(string FileName = "")
    {
        if (FileName.Length > 0 && !FileName.Equals(FullName, StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(FileName, _running.Document.Text);

            return vsSaveStatus.vsSaveSucceeded;
        }

        return UiWait.For(() => Automation.Ide.Documents.SaveAsync(_running.Document)) ? vsSaveStatus.vsSaveSucceeded : vsSaveStatus.vsSaveCancelled;
    }

    public bool Undo() => Automation.Commands.RunByName("Edit.Undo", argument: null);

    public bool Redo() => Automation.Commands.RunByName("Edit.Redo", argument: null);

    /// <summary>
    /// What to do with changes that aren't saved.
    /// </summary>
    /// <param name="save">The choice of the automation model.</param>
    /// <returns>The choice of the window.</returns>
    internal static UnsavedText UnsavedOf(vsSaveChanges save) => save switch
    {
        vsSaveChanges.vsSaveChangesYes => UnsavedText.Save,
        vsSaveChanges.vsSaveChangesNo  => UnsavedText.Drop,
        _                              => UnsavedText.Ask
    };
}
