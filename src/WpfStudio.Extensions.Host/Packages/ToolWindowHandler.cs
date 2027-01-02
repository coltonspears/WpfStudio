using System.Windows;
using System.Windows.Forms.Integration;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Registration;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Makes the content of a package's tool window.
/// </summary>
/// <param name="package">The package.</param>
/// <param name="window">What the extension says about the window.</param>
public sealed class ToolWindowHandler(RunningPackage package, ToolWindowRegistration window) : IPaneHandler
{
    /// <inheritdoc/>
    public async Task<object> CreateAsync(ContributedPane pane, CancellationToken cancellationToken = default)
    {
        var running = await package.StartAsync(cancellationToken);
        var type = PackageAttributes.ToolWindows(running.GetType())
            .Select(tool => tool.ToolType)
            .FirstOrDefault(tool => tool.FullName == window.ClassName || tool.GUID == window.Id)
            ?? running.GetType().Assembly.GetType(window.ClassName, throwOnError: true)
            ?? throw new TypeLoadException(window.ClassName);
        var made = running is AsyncPackage background
            ? await background.FindWindowPaneAsync(type, 0, true, cancellationToken)
            : running.FindWindowPane(type, 0, true);

        return ContentOf(made);
    }

    internal static object ContentOf(WindowPane pane) => pane switch
    {
        { Content: UIElement content }                                  => content,
        { Content: System.Windows.Forms.Control control }               => new WindowsFormsHost { Child = control },
        { Content: { } other }                                          => other,
        { Window: System.Windows.Forms.Control control }                => new WindowsFormsHost { Child = control },
        _                                                               => throw new NotSupportedException("The window has no content that WpfStudio can show.")
    };
}
