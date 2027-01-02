using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Extensions.Bridge;
using WpfStudio.App.Features.Extensions.Content;
using WpfStudio.App.Features.Extensions.Editors;
using WpfStudio.App.Features.Extensions.Editors.Guests;
using WpfStudio.App.Features.Extensions.Explorer;
using WpfStudio.App.Features.Extensions.Ide;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.Features.Extensions.Templates;
using WpfStudio.App.Features.Extensions.Themes;
using WpfStudio.Bridge.Code;
using WpfStudio.Core;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Building;
using WpfStudio.Extensibility.Ide.Debugging;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensibility.Languages.Signatures;
using WpfStudio.Extensions.Host;
using WpfStudio.Extensions.Host.Editing;
using WpfStudio.Extensions.Host.Editing.GuestEditors;
using WpfStudio.Extensions.Host.Studio;
using WpfStudio.Extensions.Templates;
using WpfStudio.LanguageServers;

namespace WpfStudio.App.Features.Extensions.Session;

/// <summary>
/// Registers what runs extensions inside the window.
/// </summary>
public static class ExtensionSessionEx
{
    /// <summary>
    /// Adds the host for extensions and the parts of the window that it works with.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddExtensionSession(this IServiceCollection services)
    {
        services
            .AddOptions<ExtensionHostOptions>()
            .Configure<IOptions<StudioPaths>>((host, studio) => host.Data = Path.Combine(studio.Value.DataDirectory, "extension-data"));
        services.AddExtensionHost();
        services.AddLanguageServers();
        services.AddStudioFeatures();
        services.AddSingleton(provider => new Lazy<MainWindow>(provider.GetRequiredService<MainWindow>));
        services.AddSingleton<IIdeOutput, IdeOutput>();
        services.AddSingleton<IIdeStatus, IdeStatus>();
        services.AddSingleton<IIdeDialogs, IdeDialogs>();
        services.AddSingleton<IIdePanes, IdePanes>();
        services.AddSingleton<IIdeTheme, IdeTheme>();
        services.AddSingleton<IIdeCommands, IdeCommands>();
        services.AddSingleton<IIdeBrowser, IdeBrowser>();
        services.AddSingleton<IIdeWorkspace, IdeWorkspace>();
        services.AddSingleton<IIdeCustomTools, IdeCustomTools>();
        services.AddSingleton<IIdeDebugger, IdeDebugger>();
        services.AddSingleton<IIdeDocuments, IdeDocuments>();
        services.AddSingleton<IIdeBuild, IdeBuild>();
        services.AddSingleton<IIdeProblems, IdeProblems>();
        services.AddSingleton<IdeStateWatcher>();
        services.AddSingleton<EditorProblems>();
        services.AddSingleton(provider => new Lazy<IEditorExtensions>(provider.GetRequiredService<IEditorExtensions>));
        services.AddSingleton(provider => new Lazy<IIdeDocuments>(provider.GetRequiredService<IIdeDocuments>));
        services.AddSingleton<ShownEditors>();
        services.AddSingleton<IEditorMaker, EditorMaker>();
        services.AddSingleton<IShownEditors>(provider => provider.GetRequiredService<ShownEditors>());
        services.AddSingleton(MakeCodeHelpers);
        services.AddSingleton(provider => new Lazy<CodeHelpers>(provider.GetRequiredService<CodeHelpers>));
        services.AddSingleton<CodeHelp>();
        services.AddSingleton<ICodeHelp>(provider => provider.GetRequiredService<CodeHelp>());
        services.AddSingleton<IFileTypeSource, OfferedFileTypes>();
        services.AddSingleton(provider => new Lazy<IExtensionTemplates>(provider.GetRequiredService<IExtensionTemplates>));
        services.AddSingleton<ISessionPart>(provider => provider.GetRequiredService<ShownEditors>());
        services.AddSingleton<ISessionPart>(provider => provider.GetRequiredService<CodeHelp>());
        services.AddExplorerRows();
        services.AddSingleton<ISessionPart, OfferedTemplates>();
        services.AddSingleton<ISessionPart, OfferedSnippets>();
        services.AddSingleton<ISessionPart, OfferedAnalyzers>();
        services.AddSingleton<ISessionPart, OfferedThemes>();
        services.AddSingleton<ExtensionSession>();

        return services;
    }

    // Extensions made for WpfStudio add their helpers while the window is open, the others are there from the start.
    private static CodeHelpers MakeCodeHelpers(IServiceProvider services)
    {
        var table = services.GetRequiredService<ICodeHelperTable>();

        return new CodeHelpers(
            All<ICompletionHelper>(),
            All<IHoverHelper>(),
            All<ISignatureHelper>(),
            All<IActionHelper>(),
            All<IRegionHelper>(),
            All<INavigationHelper>(),
            All<IRewriteHelper>(),
            All<ICommandHelper>(),
            All<ILensHelper>(),
            All<ILineSuggester>());

        IEnumerable<T> All<T>() => table.After(services.GetServices<T>());
    }
}
