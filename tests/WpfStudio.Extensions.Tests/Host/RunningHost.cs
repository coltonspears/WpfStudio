using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.Bridge;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Building;
using WpfStudio.Extensibility.Ide.Debugging;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Contexts;
using WpfStudio.Extensions.Host.Editing.GuestEditors;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Tests.Editing;
using WpfStudio.Extensions.Tests.Studio;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// A host with the sample extension in it, in a folder of its own.
/// </summary>
internal sealed class RunningHost : IAsyncDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("wpfstudio-host-");
    private readonly ServiceProvider _services;
    private readonly ExtensionStore _store;

    private RunningHost(IReadOnlyList<Type> parts)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IMessenger>(Messenger);
        services.AddSingleton<IContributionRegistry, ContributionRegistry>();
        services.AddSingleton<IOptions<ExtensionHostOptions>>(Options.Create(new ExtensionHostOptions { Data = Path.Combine(_folder.FullName, "data") }));
        services.AddSingleton<IIdeOutput>(Ide);
        services.AddSingleton<IIdeStatus>(Ide);
        services.AddSingleton<IIdeDialogs>(Ide);
        services.AddSingleton<IIdeInfoBars>(Ide);
        services.AddSingleton<IIdePanes>(Ide);
        services.AddSingleton<IIdeTheme>(Ide);
        services.AddSingleton<IIdeCommands>(Ide);
        services.AddSingleton<IIdeBrowser>(Ide);
        services.AddSingleton<IIdeMenus>(Ide);
        services.AddSingleton<IFileDialogService>(Ide);
        Workspace = new MemoryWorkspace(Path.Combine(_folder.FullName, "solution"), Messenger);
        services.AddSingleton<IIdeWorkspace>(Workspace);
        services.AddSingleton<IIdeDocuments>(Workspace);
        services.AddSingleton<IIdeBuild>(Workspace);
        services.AddSingleton<IIdeProblems>(Workspace);
        services.AddSingleton<IIdeCustomTools>(CustomTools);
        services.AddSingleton<IIdeDebugger>(Debugger);
        services.AddSingleton<IStudioFeature>(Features);
        services.AddSingleton<IEditorMaker>(Maker);
        services.AddExtensionHost();
        services.AddLanguageServers();
        services.AddSingleton<IPartSource>(new SampleParts(parts));
        _services = services.BuildServiceProvider();
        _ = Get<WindowStates>();
        Get<IExtensionHost>().Prepare();
        _store = new ExtensionStore(Options.Create(new ExtensionPaths
        {
            Installed = Path.Combine(_folder.FullName, "installed"),
            Downloads = Path.Combine(_folder.FullName, "downloads")
        }));
        Messenger.Register<RunningHost, ExtensionTroubleMessage>(this, (host, message) => host.Troubles.Add(message));
    }

    public RecordingIde Ide { get; } = new();

    /// <summary>
    /// The solution in the window.
    /// </summary>
    public MemoryWorkspace Workspace { get; }

    /// <summary>
    /// Its debugger.
    /// </summary>
    public MemoryDebugger Debugger { get; } = new();

    /// <summary>
    /// The custom tools of its files.
    /// </summary>
    public MemoryCustomTools CustomTools { get; } = new();

    /// <summary>
    /// What it can do beyond Visual Studio.
    /// </summary>
    public RecordingFeatures Features { get; } = new();

    /// <summary>
    /// What it lends to the editors of extensions.
    /// </summary>
    public PlainMaker Maker { get; } = new();

    public IMessenger Messenger { get; } = new WeakReferenceMessenger();

    public List<ExtensionTroubleMessage> Troubles { get; } = [];

    public ContributedCommand Command => Get<IContributionRegistry>().Commands.Single();

    public RunningPackage Package => Get<IPackageTable>().All.Single();

    /// <summary>
    /// Installs the sample and adds it to the host.
    /// </summary>
    /// <param name="parts">Parts that the test has itself.</param>
    public static async Task<RunningHost> StartAsync(params IReadOnlyList<Type> parts)
    {
        var host = new RunningHost(parts);
        await host._store.OpenAsync();
        await host.InstallAsync("Sample.vsix", SampleExtension.Write);
        host.Get<IExtensionHost>().Begin();

        return host;
    }

    /// <summary>
    /// Installs another extension and adds it to the host.
    /// </summary>
    /// <param name="name">The name of its package.</param>
    /// <param name="write">Writes the package.</param>
    public async Task InstallAsync(string name, Action<string> write)
    {
        var package = Path.Combine(_folder.FullName, name);
        write(package);
        var installed = (await _store.InstallAsync(package)).Extension ?? throw new InvalidOperationException("The sample could not be installed.");
        var index = await _store.ReadIndexAsync(installed) ?? throw new InvalidOperationException("The sample has no index.");
        Get<IExtensionHost>().Add(index, _store.FolderOf(installed));
    }

    public T Get<T>()
        where T : notnull => _services.GetRequiredService<T>();

    /// <summary>
    /// The service that asks the parts of extensions, where language servers have one as well.
    /// </summary>
    /// <typeparam name="T">The service.</typeparam>
    public T GetOwn<T>()
        where T : notnull => _services.GetServices<T>().Single(service => service.GetType().Assembly == typeof(ExtensionHostEx).Assembly);

    /// <summary>
    /// A service as an extension asks for it.
    /// </summary>
    /// <typeparam name="TService">The type that names it.</typeparam>
    /// <typeparam name="TInterface">The type it is used as.</typeparam>
    /// <returns>The service.</returns>
    public TInterface Service<TService, TInterface>()
        where TInterface : class => Get<WpfStudio.Extensions.Host.Services.ServiceTable>().GetService(typeof(TService)) as TInterface
            ?? throw new InvalidOperationException($"There is no {typeof(TService).Name}.");

    public async ValueTask DisposeAsync()
    {
        // States are shared by the whole process, so the next test must find them as at the start.
        Messenger.Send(new IdeStateChangedMessage(new IdeState()));
        WpfStudioIde.Attach([]);
        await _services.DisposeAsync();
        // The sample's library stays loaded until the process ends, and with it its file.
        try
        {
            _folder.Delete(recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}
