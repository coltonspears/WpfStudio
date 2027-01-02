using System.Reflection;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Agents.Conversations;
using WpfStudio.App.Features.Api;
using WpfStudio.App.Features.DevOps;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Extensions;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Features.Packages;
using WpfStudio.App.Features.Performance;
using WpfStudio.App.Features.Profiling;
using WpfStudio.App.ViewModels;
using WpfStudio.CodeAssist;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Core;
using WpfStudio.Core.Debugging;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Net;
using WpfStudio.Core.Wpf;
using WpfStudio.Database;
using WpfStudio.Hosting.Profiling;
using WpfStudio.Mcp;
using WpfStudio.Mcp.Tools;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Runtime.Design;
using WpfStudio.Runtime.Profiling;
using WpfStudio.Runtime.Terminal;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.App.Services;

/// <summary>The application's composition root, one method per area. It does not depend on <see cref="App"/>, so tests build the same container.</summary>
public static class StudioServices
{
    private static string DataDirectory(IServiceProvider services) => services.GetRequiredService<IOptions<StudioPaths>>().Value.DataDirectory;

    public static IServiceCollection AddWpfStudio(this IServiceCollection services, IUiDispatcher dispatcher) => services
        .AddStudioCore(dispatcher).AddNetwork().AddWorkspaceServices().AddCodeAssist().AddDesigner().AddDebugging().AddTerminal().AddDatabaseFeature().AddGit().AddDevOps().AddPackages().AddApiClient().AddProfiling().AddAgents().AddUpdates().AddExtensions().AddShell();

    public static IServiceCollection AddStudioCore(this IServiceCollection services, IUiDispatcher dispatcher)
    {
        services.AddLogging();
        services.AddOptions<StudioPaths>();
        services.AddSingleton(dispatcher);
        // Its own instance rather than WeakReferenceMessenger.Default: each container, and so each test, has its own recipients.
        services.AddSingleton<IMessenger>(_ => new WeakReferenceMessenger());
        services.AddSingleton<DesktopDialogs>();
        services.AddSingleton<IFileDialogService>(sp => sp.GetRequiredService<DesktopDialogs>());
        services.AddSingleton<IUserDialogService>(sp => sp.GetRequiredService<DesktopDialogs>());
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IDesktopService, DesktopService>();
        services.AddSingleton<IClipboardService>(ClipboardService.Shared);
        services.AddSingleton(sp => new DocumentStore(DataDirectory(sp)));
        services.AddSingleton(sp => new SettingsStore(DataDirectory(sp)));
        services.AddSingleton<WorkspaceEditTransaction>();
        // One monitor for the process: the language, preview and Code Assist clients take it as an optional constructor argument.
        services.AddSingleton(_ => new PerfMonitor());
        services.AddSingleton(sp => new PerfLog(sp.GetRequiredService<PerfMonitor>(), DataDirectory(sp)));
        return services;
    }

    /// <summary>
    /// The proxy in Settings › Network, as one live object. Handlers built from it follow later changes, so the HTTP
    /// clients below use it without being rebuilt.
    /// </summary>
    public static IServiceCollection AddNetwork(this IServiceCollection services)
    {
        services.AddSingleton<StudioWebProxy>();
        services.AddSingleton<NetworkPreferences>();
        return services;
    }

    private static System.Net.Http.HttpMessageHandler ProxiedHandler(IServiceProvider services) =>
        new System.Net.Http.SocketsHttpHandler { Proxy = services.GetRequiredService<StudioWebProxy>(), UseProxy = true };

    public static IServiceCollection AddApiClient(this IServiceCollection services)
    {
        services.AddSingleton(sp => new ApiStore(System.IO.Path.Combine(DataDirectory(sp), "api"), new WindowsSecretProtector("WpfStudio.ApiClient.v1")));
        services.AddSingleton<ApiClientViewModel>();
        return services;
    }

    public static IServiceCollection AddWorkspaceServices(this IServiceCollection services)
    {
        services.AddSingleton<WorkspaceClient>();
        services.AddSingleton<BuildService>();
        services.AddSingleton<WpfIndexService>();
        services.AddSingleton<ScaffoldingService>();
        services.AddSingleton<XamlCompletionService>();
        services.AddSingleton<XamlFormattingService>();
        return services;
    }

    public static IServiceCollection AddCodeAssist(this IServiceCollection services)
    {
        services.AddSingleton(_ => new AssistModelCatalog(AssistModelCatalog.DefaultDirectory));
        services.AddSingleton<CodeAssistEngine>();
        services.AddSingleton<CodeAssistPreferences>();
        return services;
    }

    public static IServiceCollection AddDesigner(this IServiceCollection services)
    {
        services.AddSingleton<IPreviewClient, PreviewClient>();
        services.AddSingleton<DesignerViewModel>();
        return services;
    }

    public static IServiceCollection AddDebugging(this IServiceCollection services)
    {
        services.AddSingleton<IDebugAdapterProvider>(sp => new DebuggerInstaller(null, DataDirectory(sp)));
        services.AddSingleton<DebugSession>();
        services.AddSingleton<DebuggerViewModel>();
        return services;
    }

    /// <summary>Every terminal tab and task gets the proxy in Settings › Network, read as each one starts.</summary>
    public static IServiceCollection AddTerminal(this IServiceCollection services) =>
        services.AddSingleton(sp => new TerminalViewModel(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<NetworkPreferences>().ProxyVariables));

    public static IServiceCollection AddGit(this IServiceCollection services) => services.AddSingleton<GitService>();

    /// <summary>
    /// The DevOps workbench's HTTP client goes through the proxy in Settings › Network and follows no redirect by itself:
    /// <see cref="WpfStudio.Core.DevOps.DevOpsRestClient"/> follows them, and sends the token only while the address stays on the service.
    /// </summary>
    public static IServiceCollection AddDevOps(this IServiceCollection services)
    {
        services.AddHttpClient(DevOpsClientName, client => client.Timeout = TimeSpan.FromSeconds(100))
            .ConfigurePrimaryHttpMessageHandler(sp => new System.Net.Http.SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = System.Net.DecompressionMethods.All,
                Proxy = sp.GetRequiredService<StudioWebProxy>(),
                UseProxy = true,
            });
        services.AddSingleton<IDevOpsCredentials>(sp => new DevOpsCredentials(DataDirectory(sp), sp.GetRequiredService<GitService>()));
        services.AddSingleton<DevOpsProviderFactory>(sp =>
        {
            var factory = sp.GetRequiredService<System.Net.Http.IHttpClientFactory>();
            return (target, token, settings) => target.Kind == WpfStudio.Core.DevOps.DevOpsProviderKind.AzureDevOps
                ? new WpfStudio.Core.DevOps.AzureDevOps.AzureDevOpsProvider(factory.CreateClient(DevOpsClientName), target, token) { HiddenStates = settings.HiddenStateList }
                : new WpfStudio.Core.DevOps.GitHub.GitHubProvider(factory.CreateClient(DevOpsClientName), target, token);
        });
        return services;
    }

    private const string DevOpsClientName = "devops";

    public static IServiceCollection AddPackages(this IServiceCollection services) =>
        services.AddSingleton<INuGetPackageService>(sp => new NuGetPackageService(new WpfStudio.Core.Packages.PackageSettingsStore(DataDirectory(sp))));

    /// <summary>
    /// Help > Check for updates: GitHub's release feed through the proxy in Settings › Network, and the downloads staged
    /// under the data folder. The running package's own folder is the one an update replaces.
    /// </summary>
    public static IServiceCollection AddUpdates(this IServiceCollection services)
    {
        services.AddHttpClient(UpdatesClientName, client => client.Timeout = TimeSpan.FromMinutes(30)).ConfigurePrimaryHttpMessageHandler(ProxiedHandler);
        services.AddSingleton(sp => new WpfStudio.Core.Updates.UpdateService(sp.GetRequiredService<System.Net.Http.IHttpClientFactory>().CreateClient(UpdatesClientName),
            AppContext.BaseDirectory, System.IO.Path.Combine(DataDirectory(sp), "updates"), ProductVersion));
        services.AddSingleton<IUpdateLauncher, ProcessUpdateLauncher>();
        return services;
    }

    private const string UpdatesClientName = "updates";
    private static string? ProductVersion => typeof(StudioServices).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    public static IServiceCollection AddProfiling(this IServiceCollection services)
    {
        services.AddSingleton<IMemoryProfiler, MemoryProfilerClient>();
        services.AddSingleton<IProcessMemorySampler, ProcessMemorySampler>();
        services.AddSingleton<MemoryProfilerViewModel>();
        // One trace profiler for the performance workbench and for the tools offered to agents: what either records or opens, both see.
        services.AddSingleton<TraceProfilerClient>();
        services.AddSingleton<ISharedTraceProfiler>(sp => sp.GetRequiredService<TraceProfilerClient>());
        services.AddSingleton<ITraceProfiler>(sp => sp.GetRequiredService<TraceProfilerClient>());
        services.AddSingleton<PerformanceProfilerViewModel>();
        return services;
    }

    /// <summary>
    /// The MCP server: off until Settings › Agents turns it on. Its tool sets are registered one by one, so a new area of
    /// the IDE is offered to agents by adding an <see cref="IMcpToolProvider"/> here.
    /// </summary>
    public static IServiceCollection AddAgents(this IServiceCollection services)
    {
        services.AddSingleton(sp => new McpSettingsStore(DataDirectory(sp)));
        services.AddSingleton<McpActivityLog>();
        services.AddSingleton<StudioMcpHost>();
        services.AddSingleton<IStudioHost>(sp => sp.GetRequiredService<StudioMcpHost>());
        services.AddSingleton<IMcpToolProvider, StudioToolProvider>();
        // Quick actions, coverage, search, tasks, packages, Git and the API client: one host carries their calls to the shell.
        services.AddSingleton<WorkspaceToolsMcpHost>();
        services.AddSingleton<IMcpToolProvider>(sp => new CodeActionToolProvider(sp.GetRequiredService<WorkspaceToolsMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new CoverageToolProvider(sp.GetRequiredService<WorkspaceToolsMcpHost>(), sp.GetRequiredService<IdeMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new BenchmarkToolProvider(new Features.Benchmarks.BenchmarkMcpHost(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<StudioMcpHost>())));
        services.AddSingleton<IMcpToolProvider>(sp => new SearchToolProvider(sp.GetRequiredService<WorkspaceToolsMcpHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new TaskRunnerToolProvider(sp.GetRequiredService<WorkspaceToolsMcpHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new AppLogToolProvider(new AppLogMcpHost(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<StudioMcpHost>())));
        services.AddSingleton<IMcpToolProvider>(sp => new PackageToolProvider(sp.GetRequiredService<WorkspaceToolsMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new GitToolProvider(sp.GetRequiredService<WorkspaceToolsMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new ApiClientToolProvider(sp.GetRequiredService<WorkspaceToolsMcpHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new ApiContractToolProvider(new Features.ApiContract.ApiContractMcpHost(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<ApiClientViewModel>(), sp.GetRequiredService<ApiStore>().LoadSpecificationAsync), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider, TracingToolProvider>();
        services.AddSingleton<IMcpToolProvider, MemoryToolProvider>();
        // Seeing WPF views: the preview, XAML problems and Live XAML. XAML problems come through the same host as Problems.
        services.AddSingleton<INarrator, SpeechNarrator>();
        services.AddSingleton<IdeWpfMcpHost>();
        services.AddSingleton<IMcpToolProvider>(sp => new UsageToolProvider(sp.GetRequiredService<IdeWpfMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new WpfToolProvider(sp.GetRequiredService<IdeWpfMcpHost>(), sp.GetRequiredService<IdeMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new AppKeysToolProvider(new WpfStudio.App.Features.AppKeys.AppKeysMcpHost(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<StudioMcpHost>())));
        // Building, testing, code, the editor and the debugger: one host carries their calls to the shell.
        services.AddSingleton<IdeMcpHost>();
        services.AddSingleton<IMcpToolProvider>(sp => new BuildToolProvider(sp.GetRequiredService<IdeMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new ProblemsToolProvider(sp.GetRequiredService<IdeMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new TestsToolProvider(sp.GetRequiredService<IdeMcpHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new UiTestRecordToolProvider(new WpfStudio.App.Features.UiTestRecord.UiTestRecordMcpHost(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<StudioMcpHost>())));
        // Affected tests, code structure and metrics, build timing and project structure: one more host carries their calls to the shell.
        services.AddSingleton<AnalysisMcpHost>();
        services.AddSingleton<IMcpToolProvider>(sp => new TestImpactToolProvider(sp.GetRequiredService<AnalysisMcpHost>(), sp.GetRequiredService<IdeMcpHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new CodeInsightToolProvider(sp.GetRequiredService<AnalysisMcpHost>(), sp.GetRequiredService<IdeMcpHost>(), sp.GetRequiredService<IdeMcpHost>(),
            sp.GetRequiredService<WorkspaceToolsMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new ProjectInsightToolProvider(sp.GetRequiredService<AnalysisMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new CodeToolProvider(sp.GetRequiredService<IdeMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new EditorToolProvider(sp.GetRequiredService<IdeMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<IMcpToolProvider>(sp => new DebugToolProvider(sp.GetRequiredService<IdeMcpHost>(), sp.GetRequiredService<IStudioHost>()));
        services.AddSingleton<McpServerController>();
        services.AddSingleton<McpSettingsViewModel>();
        services.AddSingleton<AgentServices>();
        services.AddSingleton(sp => new WpfStudio.Core.Agents.AgentSettingsStore(DataDirectory(sp)));
        services.AddSingleton<IAgentProcessStarter, ConPtyAgentStarter>();
        services.AddAgentConversations();
        services.AddSingleton<CodingAgentsViewModel>();
        return services;
    }

    public static IServiceCollection AddShell(this IServiceCollection services)
    {
        services.AddSingleton<FontCatalog>();
        services.AddSingleton<SpellChecker>();
        services.AddSingleton<EditorPreferences>();
        services.AddSingleton<SymbolPreferences>();
        services.AddSingleton(sp => new WorkspaceStateStore<UserTaskItem>("tasks", DataDirectory(sp)));
        services.AddSingleton(sp => new WorkspaceStateStore<FileGroup>("file-groups", DataDirectory(sp)));
        services.AddSingleton(sp => new WorkspaceStateStore<RememberedCounts>("reference-counts", DataDirectory(sp)));
        services.AddSingleton<ReferenceCountMemory>();
        // Factories, not instances: a watcher holds the paths of one workspace or one set of open files.
        services.AddSingleton<OpenDocumentWatcherFactory>(changed => new OpenDocumentWatcher(changed));
        services.AddSingleton<KnownSourceWatcherFactory>((paths, changed, reconcile, contextFiles, failed) => new KnownSourceFileWatcher(paths, changed, null, reconcile, contextFiles, failed));
        // The runtime check: what is installed, Microsoft's release metadata, and the installers it lists.
        services.AddSingleton<WpfStudio.Workspace.Runtimes.IDotNetInventorySource, WpfStudio.Workspace.Runtimes.DotNetInventorySource>();
        services.AddSingleton<WpfStudio.Workspace.Runtimes.IInstallerLauncher, ShellInstallerLauncher>();
        services.AddHttpClient("dotnet-releases", client => client.Timeout = TimeSpan.FromMinutes(30)).ConfigurePrimaryHttpMessageHandler(ProxiedHandler);
        services.AddSingleton(sp => new WpfStudio.Workspace.Runtimes.DotNetReleases(sp.GetRequiredService<System.Net.Http.IHttpClientFactory>().CreateClient("dotnet-releases")));
        services.AddSingleton(sp => new WpfStudio.Workspace.Runtimes.RuntimeInstaller(sp.GetRequiredService<System.Net.Http.IHttpClientFactory>().CreateClient("dotnet-releases"),
            sp.GetRequiredService<WpfStudio.Workspace.Runtimes.IInstallerLauncher>(), System.IO.Path.Combine(DataDirectory(sp), "downloads")));
        services.AddSingleton<WpfStudio.App.Features.Runtimes.RuntimeCheckServices>();
        services.AddSingleton(provider => new WpfStudio.App.Features.Keymap.KeymapService(
            new WpfStudio.Core.Keymap.KeymapStore(provider.GetRequiredService<IOptions<StudioPaths>>().Value.DataDirectory)));
        services.AddSingleton<ShellToolServices>();
        services.AddSingleton<ShellPanes>();
        services.AddSingleton<ShellLanguageServices>();
        services.AddSingleton<ShellDesktopServices>();
        services.AddSingleton<StudioFeatures>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<MainWindow>();
        return services;
    }
}
