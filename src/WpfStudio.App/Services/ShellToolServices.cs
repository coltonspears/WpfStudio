using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Performance;
using WpfStudio.App.Features.Profiling;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;
using WpfStudio.Database.ViewModels;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Runtime.Terminal;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.App.Services;

/// <summary>The feature panes the container builds and the shell shows.</summary>
public sealed record ShellPanes(DebuggerViewModel Debugger, TerminalViewModel Terminal, DatabasePaneViewModel Database, DesignerViewModel Designer, MemoryProfilerViewModel MemoryProfiler,
    PerformanceProfilerViewModel PerformanceProfiler);

/// <summary>The MCP server offered to coding agents: the server itself, its settings page, and the door through which its tools reach the shell.</summary>
public sealed record AgentServices(McpServerController Server, McpSettingsViewModel Settings, StudioMcpHost Host);

/// <summary>The language and project services behind the shell's editing and build commands.</summary>
public sealed record ShellLanguageServices(WorkspaceClient Workspace, BuildService Build, WpfIndexService Indexer, ScaffoldingService Scaffolding,
    WorkspaceEditTransaction Edits, XamlCompletionService Xaml, XamlFormattingService XamlFormatter, CodeAssistPreferences CodeAssist, ReferenceCountMemory ReferenceCounts);

/// <summary>How the shell reaches the user's desktop: dialogs, the shell and clipboard, and the theme.</summary>
public sealed record ShellDesktopServices(IFileDialogService Files, IUserDialogService Dialogs, IDesktopService Desktop, IClipboardService Clipboard, IThemeService Theme);

/// <summary>
/// What the tools the shell creates need from the container. They take the shell as their host, so the container cannot
/// build them itself, and the shell only hands these on.
/// </summary>
public sealed record ShellToolServices(WorkspaceStateStore<UserTaskItem> Tasks, WorkspaceStateStore<FileGroup> FileGroups,
    OpenDocumentWatcherFactory WatchOpenDocuments, KnownSourceWatcherFactory WatchSources, WpfStudio.App.Features.Runtimes.RuntimeCheckServices Runtimes, PerfLog Performance,
    NetworkPreferences Network, WpfStudio.Core.Updates.UpdateService Updates, IUpdateLauncher UpdateLauncher, AgentServices Agents, SymbolPreferences Symbols, WpfStudio.App.Features.Keymap.KeymapService Keymap);
