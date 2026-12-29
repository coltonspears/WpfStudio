namespace WpfStudio.Core;

public sealed record StudioSettings
{
    public List<string> RecentWorkspaces { get; init; } = [];
    public List<string> OpenDocuments { get; init; } = [];
    /// <summary>The workspace open when WpfStudio last closed. It opens again at start-up only with <see cref="ReopenLastWorkspace"/>.</summary>
    public string? WorkspacePath { get; init; }
    /// <summary>Open the last workspace at start-up instead of the Start page.</summary>
    public bool ReopenLastWorkspace { get; init; }
    public string Theme { get; init; } = "Dark";
    public string Configuration { get; init; } = "Debug";
    public string? StartupProject { get; init; }
    public bool ShowInlayHints { get; init; } = true;
    public bool ShowInlineBlame { get; init; } = true;
    public bool ShowCodeLens { get; init; } = true;
    /// <summary>Load files changed outside WpfStudio without asking when the editor has no unsaved edits to them.</summary>
    public bool AutoReloadUnchangedFiles { get; init; }
    public bool ShowQuickInfo { get; init; } = true;
    /// <summary>Solution Explorer nests code-behind under its XAML and partial files under their main file.</summary>
    public bool NestRelatedFiles { get; init; } = true;
    /// <summary>Solution Explorer selects the file of the editor that comes to the front.</summary>
    public bool TrackActiveFile { get; init; }
    /// <summary>Solution Explorer shows the folder on disk in place of the projects.</summary>
    public bool ShowFolderInExplorer { get; init; }
    /// <summary>The folder the last repository was cloned into; empty before the first.</summary>
    public string CloneFolder { get; init; } = "";
    /// <summary>The Output pane wraps long lines.</summary>
    public bool WrapOutput { get; init; }
    public EditorSettings Editor { get; init; } = new();
    public CodeAssistSettings CodeAssist { get; init; } = new();
    public DebuggingSettings Debugging { get; init; } = new();
    /// <summary>The proxy for outgoing HTTP requests: the API client, the DevOps workbench and .NET runtime downloads.</summary>
    public Net.NetworkSettings Network { get; init; } = new();
    /// <summary>Folders searched for assemblies a project's own output and references do not provide, such as by the XAML designer.</summary>
    public SymbolSettings Symbols { get; init; } = new();
}

/// <summary>How the debugger treats programs WpfStudio launches. The defaults are the adapter's own.</summary>
public sealed record DebuggingSettings
{
    /// <summary>Step through and stop in the solution's own code only, not in framework or package code.</summary>
    public bool JustMyCode { get; init; } = true;
    /// <summary>XAML Hot Reload: edits to a view's XAML show in an application launched with inspection.</summary>
    public bool XamlHotReload { get; init; } = true;
    /// <summary>Step over properties and operators instead of into them.</summary>
    public bool StepFiltering { get; init; } = true;
    /// <summary>The call stack lists every call, also those of libraries.</summary>
    public bool ShowExternalCode { get; init; }
    /// <summary>Pause on the program's first line.</summary>
    public bool StopAtEntry { get; init; }
    /// <summary>What Run without debugging and F5 build first. The launches with XAML inspection always rebuild the startup project and its references.</summary>
    public Contracts.BuildBeforeRun BuildBeforeRun { get; init; }
}
