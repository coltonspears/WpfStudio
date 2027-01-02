using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// The open files in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class DocumentsAutomation(IAutomation automation) : AutomationList<Document>(automation)
{
    public DTE Parent => DTE;

    /// <inheritdoc/>
    protected override IReadOnlyList<Document> Items => [.. Automation.Running.All.Select(Automation.Of)];

    public void CloseAll(vsSaveChanges Save = vsSaveChanges.vsSaveChangesPrompt)
    {
        foreach (var document in Items)
        {
            document.Close(Save);
        }
    }

    public void SaveAll()
    {
        foreach (var document in Items.Where(document => !document.Saved))
        {
            document.Save();
        }
    }

    /// <inheritdoc/>
    protected override bool IsNamed(Document item, string name) => item.FullName.Equals(name, StringComparison.OrdinalIgnoreCase) || item.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
}
