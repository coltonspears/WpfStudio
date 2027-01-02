namespace EnvDTE;

/// <summary>
/// The IDE as scripts see it.
/// </summary>
public interface _DTE
{
    string Name { get; }

    string FileName { get; }

    string Version { get; }

    object CommandBars { get; }

    Windows Windows { get; }

    Events Events { get; }

    Window MainWindow { get; }

    Window ActiveWindow { get; }

    Solution Solution { get; }

    Commands Commands { get; }

    SelectedItems SelectedItems { get; }

    string CommandLineArguments { get; }

    DTE DTE { get; }

    int LocaleID { get; }

    Documents Documents { get; }

    Document ActiveDocument { get; }

    StatusBar StatusBar { get; }

    string FullName { get; }

    bool UserControl { get; set; }

    Find Find { get; }

    vsIDEMode Mode { get; }

    ItemOperations ItemOperations { get; }

    UndoContext UndoContext { get; }

    object ActiveSolutionProjects { get; }

    string RegistryRoot { get; }

    DTE Application { get; }

    SourceControl SourceControl { get; }

    bool SuppressUI { get; set; }

    Debugger Debugger { get; }

    string Edition { get; }

    void Quit();

    object GetObject(string Name);

    Properties get_Properties(string Category, string Page);

    Window OpenFile(string ViewKind, string FileName);

    bool get_IsOpenFile(string ViewKind, string FileName);

    void ExecuteCommand(string CommandName, string CommandArgs = "");
}
