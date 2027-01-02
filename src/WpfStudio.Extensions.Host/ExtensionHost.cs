using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Contexts;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Host.Settings.Unified;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Translation;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// Runs extensions inside WpfStudio.
/// </summary>
/// <param name="assemblies">Loads the extensions' libraries.</param>
/// <param name="packages">The packages of all extensions.</param>
/// <param name="parts">The parts of all extensions.</param>
/// <param name="rules">The states that extensions describe by rules.</param>
/// <param name="frames">The frames of the extensions' windows.</param>
/// <param name="registry">What extensions add to the window.</param>
/// <param name="record">Remembers which extensions are starting.</param>
/// <param name="content">The files without code that extensions bring.</param>
/// <param name="listeners">Told of each extension.</param>
/// <param name="servers">The language servers of extensions.</param>
/// <param name="settings">The settings that extensions describe in files.</param>
/// <param name="menu">Answers for the commands of a menu that an extension opens itself.</param>
/// <param name="statics">What extensions reach through static members.</param>
/// <param name="messenger">Tells when an extension fails.</param>
internal sealed class ExtensionHost(
    IExtensionAssemblies assemblies,
    IPackageTable packages,
    IExtensionParts parts,
    IContextRules rules,
    WindowFrames frames,
    IContributionRegistry registry,
    IStartRecord record,
    IExtensionFiles content,
    IEnumerable<IExtensionListener> listeners,
    ILanguageServers servers,
    IUnifiedStore settings,
    MenuTarget menu,
    StaticServices statics,
    IMessenger messenger) : IExtensionHost
{
    private readonly Queue<Action> _waiting = [];
    private bool _hasBegun;

    /// <inheritdoc/>
    public void Prepare() => statics.Prepare();

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, string folder)
    {
        var context = assemblies.Add(extension, folder);
        var own = extension.Registration.Packages.Select(package => new RunningPackage(package, context, frames, record)).ToList();
        packages.Add(own);
        content.Add(extension, folder);
        registry.Add(ExtensionTranslator.Translate(extension, new PackageHandlers(own, settings, menu)));
        parts.Add(extension, context);
        foreach (var listener in listeners)
        {
            listener.Add(extension, context);
        }

        rules.Add(extension.Registration.Rules);
        foreach (var start in extension.Registration.AutoLoads.Where(start => !start.IsSkippedByRules))
        {
            _waiting.Enqueue(() => StartWhenActive(start, own));
        }

        if (_hasBegun)
        {
            StartWaiting();
        }
    }

    /// <inheritdoc/>
    public void Begin()
    {
        _hasBegun = true;
        parts.Begin();
        foreach (var listener in listeners)
        {
            listener.Begin();
        }

        StartWaiting();
    }

    /// <inheritdoc/>
    public void Stop()
    {
        PackageShutdown.Begin();
        UiWait.For(servers.StopAsync);
        foreach (var listener in listeners)
        {
            listener.Stop();
        }

        foreach (var package in packages.All)
        {
            try
            {
                package.Dispose();
            }
            catch (Exception error)
            {
                // The window closes either way, and the other packages must still be told.
                messenger.Send(new ExtensionTroubleMessage(package.Extension, error));
            }
        }
    }

    /// <inheritdoc/>
    public string? OwnerOf(Exception error) => Owners.Of(error);

    private void StartWaiting()
    {
        while (_waiting.TryDequeue(out var start))
        {
            start();
        }
    }

    private void StartWhenActive(AutoLoadRegistration start, IEnumerable<RunningPackage> own)
    {
        if (own.FirstOrDefault(package => package.Id == start.Package) is not { } package)
        {
            return;
        }

        // Visual Studio always begins without a solution, so what waits for that starts with the window, whatever is open by now.
        if (start.Context == VSConstants.UICONTEXT.NoSolution_guid)
        {
            _ = StartAsync(package);
        }
        else
        {
            UIContext.FromUIContextGuid(start.Context).WhenActivated(() => _ = StartAsync(package));
        }
    }

    private async System.Threading.Tasks.Task StartAsync(RunningPackage package)
    {
        // The window comes first: what a package does as it starts waits until nothing else is to be done.
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        try
        {
            await package.StartAsync();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            messenger.Send(new ExtensionTroubleMessage(package.Extension, error));
        }
    }
}
