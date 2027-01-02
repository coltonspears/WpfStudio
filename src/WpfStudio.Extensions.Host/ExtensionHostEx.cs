using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Grammars;
using WpfStudio.Extensions.Host.Automation;
using WpfStudio.Extensions.Host.Brokered;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Contexts;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Editing;
using WpfStudio.Extensions.Host.Editing.Languages;
using WpfStudio.Extensions.Host.Editing.Languages.Actions;
using WpfStudio.Extensions.Host.Editing.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.Languages.Hover;
using WpfStudio.Extensions.Host.Editing.Languages.Lenses;
using WpfStudio.Extensions.Host.Editing.Languages.Regions;
using WpfStudio.Extensions.Host.Editing.Sessions;
using WpfStudio.Extensions.Host.Explorer;
using WpfStudio.Extensions.Host.Generators;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Host.NewModel;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Settings;
using WpfStudio.Extensions.Host.Settings.Unified;
using WpfStudio.Extensions.Host.Solutions;
using WpfStudio.Extensions.Host.Studio;
using WpfStudio.Extensions.Host.Tables;
using WpfStudio.Extensions.Host.Templates;
using WpfStudio.Extensions.Host.Theming;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// Registers what runs extensions.
/// </summary>
public static class ExtensionHostEx
{
    /// <summary>
    /// Adds the host for extensions. The window's own parts behind the interfaces in the Ide folder have to be registered as well.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddExtensionHost(this IServiceCollection services)
    {
        services.AddSingleton<ITroubles, Troubles>();
        services.AddSingleton<IStandInAssemblies, StandInAssemblies>();
        services.AddSingleton<IExtensionAssemblies, ExtensionAssemblies>();
        services.AddSingleton<IExtensionFiles, ExtensionFiles>();
        services.AddSingleton<IPackageTable, PackageTable>();
        services.AddSingleton<WindowFrames>();
        services.AddSingleton<WindowStates>();
        services.AddSingleton<CommandRouter>();
        services.AddSingleton<SettingsManager>(provider => new FileSettingsManager(provider.GetRequiredService<IOptions<ExtensionHostOptions>>().Value.Data));
        services.AddUnifiedSettings();
        services.AddSingleton<OutputWindowService>();
        services.AddSingleton<IFrameNews, FrameNews>();
        services.AddSingleton<ImageService>();
        services.AddSingleton<MenuTarget>();
        services.AddSingleton<UiShellService>();
        services.AddSingleton<IRuleTerms, RuleTerms>();
        services.AddSingleton<IContextRules, ContextRules>();
        services.AddSingleton<IServiceSource, VisualStudioServices>();
        services.AddSolutionServices();
        services.AddExplorerEntries();
        services.AddTables();
        services.AddGenerators();
        services.AddSingleton<DebuggerService>();
        services.AddTemplates();
        services.AddBrokeredServices();
        services.AddNewModel();
        services.AddStudioExtensions();
        services.AddSingleton<ServiceTable>();
        services.AddSingleton<ThemeResources>();
        services.AddSingleton<IStartRecord, StartRecord>();
        services.AddSingleton<StaticServices>();
        services.AddSingleton<IExtensionHost, ExtensionHost>();

        return services;
    }

    private static void AddSolutionServices(this IServiceCollection services)
    {
        services.AddSingleton<IdeServices>();
        services.AddSingleton(provider => new ProjectServices(
            provider.GetRequiredService<IIdeWorkspace>(),
            new Lazy<IProjectAutomation>(provider.GetRequiredService<IAutomation>),
            new Lazy<IFileOpener>(provider.GetRequiredService<RunningDocuments>)));
        services.AddSingleton<IOpenProjects, OpenProjects>();
        services.AddSingleton<RunningDocuments>();
        services.AddSingleton<IRunningDocuments>(provider => provider.GetRequiredService<RunningDocuments>());
        services.AddSingleton<IAutomation, AutomationModel>();
        services.AddSingleton<SolutionService>();
        services.AddSingleton<BuildManagerService>();
        services.AddSingleton<SelectionService>();
        services.AddSingleton<DocumentTableService>();
        services.AddSingleton<OpenDocumentService>();
        services.AddSingleton<EditPermissionService>();
        services.AddSingleton<DifferenceService>();
        services.AddSingleton<IServiceSource, WorkspaceServices>();
        services.AddSingleton<ITaskSink, TaskSink>();
        services.AddSingleton<IVsHierarchyItemManager, HierarchyItemManager>();
        services.AddSingleton<IPartSource, ShellParts>();
        services.AddSingleton<IPartSource, EditorParts>();
        services.AddSingleton<PriorityCommands>();
        services.AddSingleton<TextManagerService>();
        services.AddSingleton<EditorExtensions>();
        services.AddSingleton<IEditorExtensions>(provider => provider.GetRequiredService<EditorExtensions>());
        services.AddSingleton(provider => new Lazy<ITextViews>(provider.GetRequiredService<EditorExtensions>));
        services.AddLanguageHelpers();
        services.AddSingleton<ExtensionComposition>();
        services.AddSingleton<IExtensionParts>(provider => provider.GetRequiredService<ExtensionComposition>());
    }

    private static void AddUnifiedSettings(this IServiceCollection services)
    {
        services.AddSingleton<SettingsTable>();
        services.AddSingleton<ISettingsTable>(provider => provider.GetRequiredService<SettingsTable>());
        services.AddSingleton<IExtensionListener>(provider => provider.GetRequiredService<SettingsTable>());
        services.AddSingleton<IUnifiedStore, UnifiedStore>();
        services.AddSingleton<IServiceSource, UnifiedServices>();
    }

    private static void AddTables(this IServiceCollection services)
    {
        services.AddSingleton<TableManagers>();
        services.AddSingleton<ITableManagerProvider>(provider => provider.GetRequiredService<TableManagers>());
        services.AddSingleton<IPartSource>(provider => provider.GetRequiredService<TableManagers>());
        services.AddSingleton<ErrorList>();
        services.AddSingleton<IServiceSource, TableServices>();
    }

    private static void AddGenerators(this IServiceCollection services)
    {
        services.AddSingleton<GeneratorTable>();
        services.AddSingleton<IGeneratorTable>(provider => provider.GetRequiredService<GeneratorTable>());
        services.AddSingleton<IExtensionListener>(provider => provider.GetRequiredService<GeneratorTable>());
        services.AddSingleton(provider => new Lazy<IAutomation>(provider.GetRequiredService<IAutomation>));
        services.AddSingleton<ICustomTools, CustomTools>();
        services.AddSingleton<IExtensionListener, CustomToolMenu>();
    }

    private static void AddTemplates(this IServiceCollection services)
    {
        services.AddSingleton<TemplateTable>();
        services.AddSingleton<ITemplateTable>(provider => provider.GetRequiredService<TemplateTable>());
        services.AddSingleton<IExtensionListener>(provider => provider.GetRequiredService<TemplateTable>());
        services.AddSingleton<IWizards, Wizards>();
        services.AddSingleton<ItemMaker>();
        services.AddSingleton<ProjectMaker>();
        services.AddSingleton<IExtensionTemplates, ExtensionTemplates>();
    }

    private static void AddLanguageHelpers(this IServiceCollection services)
    {
        services.AddSingleton<IGrammarCatalog, GrammarCatalog>();
        services.AddSingleton<IFileKinds>(provider => provider.GetRequiredService<EditorExtensions>());
        services.AddSingleton<IOpenSessions>(provider => provider.GetRequiredService<EditorExtensions>());
        services.AddSingleton<ICompletionHelper, CompletionHelper>();
        services.AddSingleton<IHoverHelper, HoverHelper>();
        services.AddSingleton<IActionHelper, ActionHelper>();
        services.AddSingleton<IRegionHelper, RegionHelper>();
        services.AddSingleton<ILensHelper, LensHelper>();
        services.AddSingleton<ICommandHelper, CommandHelper>();
    }
}
