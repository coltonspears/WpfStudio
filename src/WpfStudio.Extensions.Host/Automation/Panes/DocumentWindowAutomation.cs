using System.IO;
using EnvDTE;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Documents;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The tab of an open file in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="running">The open file.</param>
internal sealed class DocumentWindowAutomation(IAutomation automation, RunningDocument running) : WindowAutomation(automation)
{
    /// <inheritdoc/>
    public override string Caption => Path.GetFileName(running.Document.Path);

    /// <inheritdoc/>
    public override string Kind => "Document";

    /// <inheritdoc/>
    public override vsWindowType Type => vsWindowType.vsWindowTypeDocument;

    /// <inheritdoc/>
    public override Document Document => Automation.Of(running);

    /// <inheritdoc/>
    public override ProjectItem? ProjectItem => Automation.ItemAt(running.Document.Path);

    /// <inheritdoc/>
    public override object? Object => Document.Object("TextDocument");

    /// <inheritdoc/>
    public override object? Selection => Document.Selection;

    /// <inheritdoc/>
    public override void Activate() => running.Frame.Show();

    /// <inheritdoc/>
    public override void Close(vsSaveChanges SaveChanges = vsSaveChanges.vsSaveChangesNo) => running.Frame.CloseFrame((uint)(SaveChanges switch
    {
        vsSaveChanges.vsSaveChangesYes => __FRAMECLOSE.FRAMECLOSE_SaveIfDirty,
        vsSaveChanges.vsSaveChangesNo  => __FRAMECLOSE.FRAMECLOSE_NoSave,
        _                              => __FRAMECLOSE.FRAMECLOSE_PromptSave
    }));
}
