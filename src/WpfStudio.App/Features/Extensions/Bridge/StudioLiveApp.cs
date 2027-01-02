using WpfStudio.Bridge.Xaml;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// The application that runs under Live XAML, for extensions.
/// </summary>
/// <param name="views">Looks into the application.</param>
internal sealed class StudioLiveApp(IWpfHost views) : ILiveApp
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<XamlElement>?> ReadAsync(CancellationToken cancellationToken = default) =>
        await views.GetLiveTreeAsync(refresh: true, cancellationToken) is { } tree ? [.. tree.Nodes.Select(node => node.ToElement())] : null;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ElementProperty>?> ReadPropertiesAsync(string elementId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await views.InspectLiveAsync(elementId, cancellationToken) is { } found ? [.. found.Element.Properties.Select(property => property.ToProperty())] : null;
        }
        catch (InvalidOperationException)
        {
            // The element went away since the extension saw it, or the application is paused in the debugger.
            return null;
        }
    }
}
