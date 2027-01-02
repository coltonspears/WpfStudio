using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Registration;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// A package of an extension, started when something of it is first needed.
/// </summary>
/// <param name="registration">What the extension says about the package.</param>
/// <param name="context">Loads the extension's libraries.</param>
/// <param name="frames">Learns which windows the package can open.</param>
/// <param name="record">Remembers that the package starts, in case it takes the program down.</param>
public sealed class RunningPackage(PackageRegistration registration, ExtensionLoadContext context, WindowFrames frames, IStartRecord record) : IDisposable
{
    private System.Threading.Tasks.Task<Package>? _starting;
    private Package? _package;

    /// <summary>
    /// The package's id.
    /// </summary>
    public Guid Id => registration.Id;

    /// <summary>
    /// The name of the extension.
    /// </summary>
    public string Extension => context.Name ?? registration.Name;

    /// <summary>
    /// The package once it has started, or null.
    /// </summary>
    public Package? Package => _package;

    /// <summary>
    /// Starts the package, or waits for the start that is under way. A package that failed once isn't tried again.
    /// </summary>
    /// <param name="cancellationToken">Ends the wait. The start itself goes on.</param>
    /// <returns>The running package.</returns>
    public async System.Threading.Tasks.Task<Package> StartAsync(CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        _starting ??= StartRecordedAsync();

        return await _starting.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Finds one of the package's commands.
    /// </summary>
    /// <param name="id">The command's id.</param>
    /// <returns>The command, or null when the package hasn't started or didn't add it.</returns>
    public MenuCommand? FindCommand(CommandID id) => _package?.MenuCommands.FindCommand(id);

    /// <inheritdoc/>
    public void Dispose() => (_package as IDisposable)?.Dispose();

    private async System.Threading.Tasks.Task<Package> StartRecordedAsync()
    {
        record.Begin(context.Id);
        try
        {
            return await StartCoreAsync();
        }
        finally
        {
            record.End(context.Id);
        }
    }

    private async System.Threading.Tasks.Task<Package> StartCoreAsync()
    {
        var type = context.LoadOwn(registration.Assembly).GetType(registration.ClassName, throwOnError: true)
            ?? throw new TypeLoadException(registration.ClassName);
        var package = (Package)(Activator.CreateInstance(type) ?? throw new TypeLoadException(registration.ClassName));
        frames.Add(package);
        if (package is AsyncPackage background)
        {
            // Visual Studio starts these away from the UI thread, and their code switches to it where it has to.
            await System.Threading.Tasks.Task.Run(() => background.InitializeCoreAsync(new Progress<ServiceProgressData>()));
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            _package = package;
            await background.AfterLoadedAsync();
        }
        else
        {
            package.InitializeCore();
            _package = package;
        }

        return package;
    }
}
