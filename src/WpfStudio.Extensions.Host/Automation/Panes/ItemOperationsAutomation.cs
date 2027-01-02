using System.IO;
using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// What can be done with files in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class ItemOperationsAutomation(IAutomation automation) : AutomationObject(automation)
{
    public DTE Parent => DTE;

    private Project ActiveProject => DTE.ActiveSolutionProjects is object[] { Length: > 0 } active && active[0] is Project project ? project : throw new InvalidOperationException("No project is open.");

    public Window? OpenFile(string FileName, string ViewKind = EnvDTE.Constants.vsViewKindAny) => Automation.Running.Open(FileName) is { } open ? Automation.Of(open).ActiveWindow : null;

    public bool IsFileOpen(string FileName, string ViewKind = EnvDTE.Constants.vsViewKindAny) => Automation.Running.Find(FileName) is not null;

    // WpfStudio has no files without a name, so the new one goes to the folder for temporary files.
    public Window? NewFile(string Item = @"General\Text File", string Name = "", string ViewKind = EnvDTE.Constants.vsViewKindAny)
    {
        var folder = Directory.CreateTempSubdirectory("WpfStudio-").FullName;
        var path = Path.Combine(folder, Name.Length > 0 ? Path.GetFileName(Name) : "TextFile1.txt");
        File.WriteAllText(path, "");

        return OpenFile(path);
    }

    public ProjectItem? AddExistingItem(string FileName) => ActiveProject.ProjectItems.AddFromFile(FileName);

    public Window Navigate(string URL = "", vsNavigateOptions Options = vsNavigateOptions.vsNavigateOptionsDefault)
    {
        Automation.Ide.Browser.Open(URL);

        return DTE.MainWindow;
    }
}
