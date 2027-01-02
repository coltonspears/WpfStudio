namespace Microsoft.VisualStudio;

/// <summary>
/// Values that Visual Studio's services use.
/// </summary>
public static partial class VSConstants
{
    /// <summary>
    /// The commands of the window.
    /// </summary>
    public enum VSStd97CmdID
    {
        Copy = 15,
        Cut = 16,
        Delete = 17,
        Paste = 26,
        Redo = 29,
        SelectAll = 31,
        Undo = 43,
        Find = 97,
        NewProject = 216,
        OpenProject = 217,
        FileOpen = 222,
        FileClose = 223,
        SaveSolution = 224,
        Replace = 230,
        Goto = 231,
        StepInto = 248,
        StepOver = 249,
        StepOut = 250,
        ToggleBreakpoint = 255,
        Start = 295,
        SaveProjectItem = 331,
        ViewCode = 333,
        StartNoDebug = 368,
        F1Help = 377,
        CloseDocument = 658,
        Escape = 743,
        BuildSln = 882,
        RebuildSln = 883,
        CleanSln = 885,
        BuildSel = 886,
        GotoDefn = 935,
        GotoDecl = 936,
        FindReferences = 1915,
    }
}
