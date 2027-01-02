namespace Microsoft.VisualStudio;

/// <summary>
/// Results, ids and states that extensions share with the IDE.
/// </summary>
public static partial class VSConstants
{
    public const int S_OK = 0;
    public const int S_FALSE = 1;
    public const int E_NOTIMPL = unchecked((int)0x80004001);
    public const int E_NOINTERFACE = unchecked((int)0x80004002);
    public const int E_POINTER = unchecked((int)0x80004003);
    public const int E_ABORT = unchecked((int)0x80004004);
    public const int E_FAIL = unchecked((int)0x80004005);
    public const int E_UNEXPECTED = unchecked((int)0x8000FFFF);
    public const int E_ACCESSDENIED = unchecked((int)0x80070005);
    public const int E_HANDLE = unchecked((int)0x80070006);
    public const int E_OUTOFMEMORY = unchecked((int)0x8007000E);
    public const int E_INVALIDARG = unchecked((int)0x80070057);
    public const int E_PENDING = unchecked((int)0x8000000A);
    public const int OLE_E_PROMPTSAVECANCELLED = unchecked((int)0x8004000C);

    public const uint VSITEMID_NIL = 0xFFFFFFFF;
    public const uint VSITEMID_ROOT = 0xFFFFFFFE;
    public const uint VSITEMID_SELECTION = 0xFFFFFFFD;
    public const uint VSCOOKIE_NIL = 0;

    public static readonly Guid LOGVIEWID_Any = LOGVIEWID.Any_guid;
    public static readonly Guid LOGVIEWID_Primary = LOGVIEWID.Primary_guid;
    public static readonly Guid LOGVIEWID_Debugging = LOGVIEWID.Debugging_guid;
    public static readonly Guid LOGVIEWID_Code = LOGVIEWID.Code_guid;
    public static readonly Guid LOGVIEWID_Designer = LOGVIEWID.Designer_guid;
    public static readonly Guid LOGVIEWID_TextView = LOGVIEWID.TextView_guid;
    public static readonly Guid LOGVIEWID_UserChooseView = LOGVIEWID.UserChooseView_guid;

    public static readonly Guid GUID_VSStandardCommandSet97 = new("5efc7975-14bc-11cf-9b2b-00aa00573819");
    public static readonly Guid VSStd2K = new("1496a755-94de-11d0-8c3f-00c04fc2aae2");
    public static readonly Guid GUID_TextEditorFactory = new("8B382828-6202-11D1-8870-0000F87579D2");
    public static readonly Guid VsStd2010 = new("5dd0bb59-7076-4c59-88d3-de36931f63f0");

    public enum VSITEMID : uint
    {
        Nil = 0xFFFFFFFF,
        Root = 0xFFFFFFFE,
        Selection = 0xFFFFFFFD
    }

    public enum VSSELELEMID
    {
        SEID_UndoManager = 0,
        SEID_WindowFrame = 1,
        SEID_DocumentFrame = 2,
        SEID_StartupProject = 3,
        SEID_PropertyBrowserSID = 4,
        SEID_UserContext = 5,
        SEID_ResultList = 6,
        SEID_LastWindowFrame = 7
    }

    public enum MessageBoxResult
    {
        IDOK = 1,
        IDCANCEL = 2,
        IDABORT = 3,
        IDRETRY = 4,
        IDIGNORE = 5,
        IDYES = 6,
        IDNO = 7,
        IDCLOSE = 8,
        IDHELP = 9,
        IDTRYAGAIN = 10,
        IDCONTINUE = 11
    }

    public static class LOGVIEWID
    {
        public const string Any_string = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF";
        public const string Debugging_string = "7651A700-06E5-11D1-8EBD-00A0C90F26EA";
        public const string Code_string = "7651A701-06E5-11D1-8EBD-00A0C90F26EA";
        public const string Designer_string = "7651A702-06E5-11D1-8EBD-00A0C90F26EA";
        public const string TextView_string = "7651A703-06E5-11D1-8EBD-00A0C90F26EA";
        public const string UserChooseView_string = "7651A704-06E5-11D1-8EBD-00A0C90F26EA";

        public static readonly Guid Any_guid = new(Any_string);
        public static readonly Guid Primary_guid = Guid.Empty;
        public static readonly Guid Debugging_guid = new(Debugging_string);
        public static readonly Guid Code_guid = new(Code_string);
        public static readonly Guid Designer_guid = new(Designer_string);
        public static readonly Guid TextView_guid = new(TextView_string);
        public static readonly Guid UserChooseView_guid = new(UserChooseView_string);
    }

    public static class CMDSETID
    {
        public static readonly Guid StandardCommandSet97_guid = GUID_VSStandardCommandSet97;
        public static readonly Guid StandardCommandSet2K_guid = VSStd2K;
        public static readonly Guid StandardCommandSet2010_guid = VsStd2010;
        public static readonly Guid StandardCommandSet11_guid = new("D63DB1F0-404E-4B21-9648-CA8D99245EC3");

        // WpfStudio has none of the commands of these sets, and the ids are its own.
        public static readonly Guid StandardCommandSet12_guid = new("0D1E6C1F-3E0A-4F5B-8C57-7C5B3A2F0112");
        public static readonly Guid StandardCommandSet14_guid = new("0D1E6C1F-3E0A-4F5B-8C57-7C5B3A2F0114");
        public static readonly Guid StandardCommandSet15_guid = new("0D1E6C1F-3E0A-4F5B-8C57-7C5B3A2F0115");
        public static readonly Guid StandardCommandSet16_guid = new("0D1E6C1F-3E0A-4F5B-8C57-7C5B3A2F0116");
    }

    public static class ItemTypeGuid
    {
        public static readonly Guid PhysicalFile_guid = new(EnvDTE.Constants.vsProjectItemKindPhysicalFile);
        public static readonly Guid PhysicalFolder_guid = new(EnvDTE.Constants.vsProjectItemKindPhysicalFolder);
        public static readonly Guid VirtualFolder_guid = new(EnvDTE.Constants.vsProjectItemKindVirtualFolder);
    }

    public static class StandardToolWindows
    {
        public static readonly Guid SolutionExplorer = new(EnvDTE.Constants.vsWindowKindSolutionExplorer);
        public static readonly Guid Output = new(EnvDTE.Constants.vsWindowKindOutput);
        public static readonly Guid TaskList = new(EnvDTE.Constants.vsWindowKindTaskList);
    }

    public static class NewDocumentStateReason
    {
        // Only WpfStudio reads it, so the id is its own.
        public static readonly Guid Navigation = new("0D1E6C1F-3E0A-4F5B-8C57-7C5B3A2F0201");
    }

    public static class VsTextBufferUserDataGuid
    {
        // Only WpfStudio reads it, so the id is its own.
        public static readonly Guid VsBufferEncodingPromptOnLoad_guid = new("0D1E6C1F-3E0A-4F5B-8C57-7C5B3A2F0202");
    }

    public static class OutputWindowPaneGuid
    {
        public const string BuildOutputPane_string = "1BD8A850-02D1-11d1-BEE7-00A0C913D1F8";
        public const string DebugPane_string = "FC076020-078A-11D1-A7DF-00A0C9110051";
        public const string GeneralPane_string = "3C24D581-5591-4884-A571-9FE89915CD64";

        // WpfStudio has no such pane, so the id is its own.
        public const string SortedBuildOutputPane_string = "5F1C7B5E-8F0B-4B57-9D0B-6B7D9A0C2E11";

        public static readonly Guid BuildOutputPane_guid = new(BuildOutputPane_string);
        public static readonly Guid DebugPane_guid = new(DebugPane_string);
        public static readonly Guid GeneralPane_guid = new(GeneralPane_string);
        public static readonly Guid SortedBuildOutputPane_guid = new(SortedBuildOutputPane_string);
    }

    public static class UICONTEXT
    {
        public const string NoSolution_string = "ADFC4E64-0397-11D1-9F4E-00A0C911004F";
        public const string SolutionExists_string = "F1536EF8-92EC-443C-9ED7-FDADF150DA82";
        public const string SolutionOpening_string = "D2567162-F94F-4091-8798-A096E61B8B50";
        public const string SolutionExistsAndFullyLoaded_string = "10534154-102D-46E2-ABA8-A6BFA25BA0BE";
        public const string SolutionExistsAndNotBuildingAndNotDebugging_string = "D0E4DEEC-1B53-4CDA-8559-D454583AD23B";
        public const string SolutionBuilding_string = "ADFC4E60-0397-11D1-9F4E-00A0C911004F";
        public const string SolutionHasSingleProject_string = "ADFC4E66-0397-11D1-9F4E-00A0C911004F";
        public const string SolutionHasMultipleProjects_string = "93694FA0-0397-11D1-9F4E-00A0C911004F";
        public const string NotBuildingAndNotDebugging_string = "48EA4A80-F14E-4107-88FA-8D0016F30B9C";
        public const string Debugging_string = "ADFC4E61-0397-11D1-9F4E-00A0C911004F";
        public const string DesignMode_string = "ADFC4E63-0397-11D1-9F4E-00A0C911004F";
        public const string CodeWindow_string = "8FE2DF1D-E0DA-4EBE-9D5C-415D40E487B5";
        public const string ShellInitialized_string = "E80EF1CB-6D64-4609-8FAA-FEACFD3BC89F";
        public const string CSharpProject_string = "FAE04EC1-301F-11D3-BF4B-00C04F79EFBC";
        public const string FolderOpened_string = "4646B819-1AE0-4E79-97F4-8A8176FDD664";
        public const string RepositoryOpen_string = "D8CDD15A-D1F0-4AD5-B0F4-2DE654546D5B";

        public static readonly Guid NoSolution_guid = new(NoSolution_string);
        public static readonly Guid SolutionExists_guid = new(SolutionExists_string);
        public static readonly Guid SolutionOpening_guid = new(SolutionOpening_string);
        public static readonly Guid SolutionExistsAndFullyLoaded_guid = new(SolutionExistsAndFullyLoaded_string);
        public static readonly Guid SolutionExistsAndNotBuildingAndNotDebugging_guid = new(SolutionExistsAndNotBuildingAndNotDebugging_string);
        public static readonly Guid SolutionBuilding_guid = new(SolutionBuilding_string);
        public static readonly Guid SolutionHasSingleProject_guid = new(SolutionHasSingleProject_string);
        public static readonly Guid SolutionHasMultipleProjects_guid = new(SolutionHasMultipleProjects_string);
        public static readonly Guid NotBuildingAndNotDebugging_guid = new(NotBuildingAndNotDebugging_string);
        public static readonly Guid Debugging_guid = new(Debugging_string);
        public static readonly Guid DesignMode_guid = new(DesignMode_string);
        public static readonly Guid CodeWindow_guid = new(CodeWindow_string);
        public static readonly Guid ShellInitialized_guid = new(ShellInitialized_string);
        public static readonly Guid CSharpProject_guid = new(CSharpProject_string);
        public static readonly Guid FolderOpened_guid = new(FolderOpened_string);
        public static readonly Guid RepositoryOpen_guid = new(RepositoryOpen_string);
    }
}
