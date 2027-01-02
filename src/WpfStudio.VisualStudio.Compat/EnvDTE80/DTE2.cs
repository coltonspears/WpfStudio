using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// The IDE as scripts see it.
/// </summary>
public interface DTE2 : _DTE
{
    new string Name { get; }

    new string FileName { get; }

    new string Version { get; }

    new object CommandBars { get; }

    new EnvDTE.Windows Windows { get; }

    new Events Events { get; }

    new Window MainWindow { get; }

    new Window ActiveWindow { get; }

    new Solution Solution { get; }

    new Commands Commands { get; }

    new SelectedItems SelectedItems { get; }

    new string CommandLineArguments { get; }

    new DTE DTE { get; }

    new int LocaleID { get; }

    new Documents Documents { get; }

    new Document ActiveDocument { get; }

    new StatusBar StatusBar { get; }

    new string FullName { get; }

    new bool UserControl { get; set; }

    new Find Find { get; }

    new vsIDEMode Mode { get; }

    new ItemOperations ItemOperations { get; }

    new UndoContext UndoContext { get; }

    new object ActiveSolutionProjects { get; }

    new string RegistryRoot { get; }

    new DTE Application { get; }

    new SourceControl SourceControl { get; }

    new bool SuppressUI { get; set; }

    new Debugger Debugger { get; }

    new string Edition { get; }

    new void Quit();

    new object GetObject(string Name);

    new Properties get_Properties(string Category, string Page);

    new Window OpenFile(string ViewKind, string FileName);

    new bool get_IsOpenFile(string ViewKind, string FileName);

    new void ExecuteCommand(string CommandName, string CommandArgs = "");

    ToolWindows ToolWindows { get; }

    uint GetThemeColor(vsThemeColors Element);
}
