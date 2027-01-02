using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using WpfStudio.Bridge;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Theming;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// Fills in what extensions reach through static members.
/// </summary>
/// <param name="services">What extensions can ask for.</param>
/// <param name="frames">The frames of the extensions' windows.</param>
/// <param name="settings">Where extensions keep their settings.</param>
/// <param name="tasks">Shows the error lists of extensions.</param>
/// <param name="theme">The colours and icons of the window.</param>
/// <param name="resources">The colours and styles that extensions look up.</param>
/// <param name="features">What WpfStudio can do beyond Visual Studio.</param>
/// <param name="options">Where the data of extensions is kept.</param>
internal sealed class StaticServices(
    ServiceTable services,
    WindowFrames frames,
    SettingsManager settings,
    ITaskSink tasks,
    IIdeTheme theme,
    ThemeResources resources,
    IEnumerable<IStudioFeature> features,
    IOptions<ExtensionHostOptions> options)
{
    /// <summary>
    /// Fills them in. Has to happen on the UI thread before the first extension is loaded.
    /// </summary>
    public void Prepare()
    {
        ThreadHelper.UseContext(new JoinableTaskContext());
        ServiceProvider.GlobalProvider = new ServiceProvider(services);
        ServiceProvider.Shared = services;
        ServiceProvider.Host = frames;
        TaskProvider.Sink = tasks;
        SettingsManager.Current = settings;
        PackageFolders.Roaming = options.Value.Data;
        PackageFolders.Local = Path.Combine(options.Value.Data, "local");
        OwnImages.Draw = name => theme.DrawIcon(name) as ImageSource;
        OwnImages.CatalogGlyph = CatalogIcons.GlyphOf;
        resources.Attach(Application.Current);
        WpfStudioIde.Attach([.. features]);

        // Classes of Windows Forms such as SendKeys refuse to work without somebody who passes messages on, which the window does.
        System.Windows.Forms.Application.RegisterMessageLoop(() => true);
    }
}
