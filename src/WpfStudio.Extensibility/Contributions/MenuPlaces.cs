namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// The places in WpfStudio's menus that commands can be added to.
/// </summary>
public static class MenuPlaces
{
    /// <summary>
    /// The File menu.
    /// </summary>
    public const string File = "File";

    /// <summary>
    /// The Edit menu.
    /// </summary>
    public const string Edit = "Edit";

    /// <summary>
    /// The View menu.
    /// </summary>
    public const string View = "View";

    /// <summary>
    /// The Code menu.
    /// </summary>
    public const string Code = "Code";

    /// <summary>
    /// The Build menu.
    /// </summary>
    public const string Build = "Build";

    /// <summary>
    /// The Debug menu.
    /// </summary>
    public const string Debug = "Debug";

    /// <summary>
    /// The Tools menu.
    /// </summary>
    public const string Tools = "Tools";

    /// <summary>
    /// The Window menu.
    /// </summary>
    public const string Window = "Window";

    /// <summary>
    /// The Help menu.
    /// </summary>
    public const string Help = "Help";

    /// <summary>
    /// The Extensions menu, which also holds the menus that an extension adds to the menu bar.
    /// </summary>
    public const string Extensions = "Extensions";

    /// <summary>
    /// The menu of a right click in a code editor.
    /// </summary>
    public const string EditorContext = "EditorContext";

    /// <summary>
    /// The menu of a document's tab.
    /// </summary>
    public const string TabContext = "TabContext";

    /// <summary>
    /// The menu of the solution in the Solution Explorer.
    /// </summary>
    public const string SolutionContext = "SolutionContext";

    /// <summary>
    /// The menu of a project in the Solution Explorer.
    /// </summary>
    public const string ProjectContext = "ProjectContext";

    /// <summary>
    /// The menu of a folder in the Solution Explorer.
    /// </summary>
    public const string FolderContext = "FolderContext";

    /// <summary>
    /// The menu of a file in the Solution Explorer.
    /// </summary>
    public const string FileContext = "FileContext";

    /// <summary>
    /// The row of added buttons below the run toolbar.
    /// </summary>
    public const string Toolbar = "Toolbar";
}
