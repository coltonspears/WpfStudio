using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TaskStatusCenter;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// The services of Visual Studio that WpfStudio has, each under the names by which extensions ask for it.
/// </summary>
/// <param name="output">The Output pane.</param>
/// <param name="outputWindow">The Output pane as extensions see it.</param>
/// <param name="status">The status bar.</param>
/// <param name="dialogs">The dialogs.</param>
/// <param name="infoBars">The message bars.</param>
/// <param name="browser">Opens web pages.</param>
/// <param name="shell">The window.</param>
/// <param name="packages">The packages of all extensions.</param>
/// <param name="settings">Where extensions keep their settings.</param>
/// <param name="images">The pictures of the image catalogue.</param>
internal sealed class VisualStudioServices(
    IIdeOutput output,
    OutputWindowService outputWindow,
    IIdeStatus status,
    IIdeDialogs dialogs,
    IIdeInfoBars infoBars,
    IIdeBrowser browser,
    UiShellService shell,
    IPackageTable packages,
    SettingsManager settings,
    ImageService images) : IServiceSource
{
    /// <inheritdoc/>
    public IEnumerable<ProvidedService> Services { get; } = Create(output, outputWindow, status, dialogs, infoBars, browser, shell, packages, settings, images);

    private static IEnumerable<ProvidedService> Create(
        IIdeOutput output,
        OutputWindowService outputWindow,
        IIdeStatus status,
        IIdeDialogs dialogs,
        IIdeInfoBars infoBars,
        IIdeBrowser browser,
        UiShellService shell,
        IPackageTable packages,
        SettingsManager settings,
        ImageService images)
    {
        yield return new ProvidedService([typeof(SVsOutputWindow), typeof(IVsOutputWindow)], () => outputWindow);
        yield return new ProvidedService([typeof(SVsGeneralOutputWindowPane), typeof(IVsOutputWindowPane)], () => outputWindow.General);
        yield return new ProvidedService([typeof(SVsStatusbar), typeof(IVsStatusbar)], () => new StatusbarService(status));
        yield return new ProvidedService([typeof(SVsActivityLog), typeof(IVsActivityLog)], () => new ActivityLogService(output));
        yield return new ProvidedService([typeof(SVsUIShell), typeof(IVsUIShell), typeof(IVsUIShell2), typeof(IVsUIShell4), typeof(IVsUIShell5), typeof(IVsUIShell7)], () => shell);
        yield return new ProvidedService([typeof(SVsShell), typeof(IVsShell)], () => new ShellService(packages));
        yield return new ProvidedService([typeof(SVsInfoBarUIFactory), typeof(IVsInfoBarUIFactory)], () => new InfoBarFactory(infoBars));
        yield return new ProvidedService([typeof(SVsFileChangeEx), typeof(IVsFileChangeEx)], () => new FileChangeService());
        yield return new ProvidedService([typeof(SVsWebBrowsingService), typeof(IVsWebBrowsingService)], () => new WebBrowsingService(browser));
        yield return new ProvidedService([typeof(SVsThreadedWaitDialogFactory), typeof(IVsThreadedWaitDialogFactory)], () => new WaitDialogFactory(status));
        yield return new ProvidedService([typeof(SVsTaskStatusCenterService), typeof(IVsTaskStatusCenterService)], () => new TaskCenterService(status));
        yield return new ProvidedService([typeof(SVsSettingsManager), typeof(IVsSettingsManager)], () => new SettingsManagerService(settings));
        yield return new ProvidedService([typeof(SVsImageService), typeof(IVsImageService2)], () => images);
    }
}
