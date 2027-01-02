using WpfStudio.Bridge.Xaml;
using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// Describes elements of the designer and of the running application in the way extensions get them.
/// </summary>
internal static class XamlElementEx
{
    /// <summary>
    /// An element in the designer.
    /// </summary>
    /// <param name="node">The element.</param>
    public static XamlElement ToElement(this PreviewNode node) => new(
        node.Id,
        node.ParentId,
        node.Type,
        node.Name ?? "",
        node.Bounds is { } bounds ? new ElementBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height) : null,
        node.Source is { } source ? new ElementSource(source.Path, source.Line, source.Column) : null);

    /// <summary>
    /// An element in the running application. The application knows only the name of a view within its own library, not the file.
    /// </summary>
    /// <param name="node">The element.</param>
    public static XamlElement ToElement(this InspectionNode node) => new(
        node.Id,
        node.ParentId ?? node.LogicalParentId,
        node.Type,
        node.Name ?? "",
        node.Bounds is { } bounds ? new ElementBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height) : null,
        Source: null);

    /// <summary>
    /// A property in the designer.
    /// </summary>
    /// <param name="property">The property.</param>
    public static ElementProperty ToProperty(this PreviewProperty property) => new(
        property.Name,
        property.Type,
        property.Value,
        property.ValueSource,
        property.BindingPath,
        property.BindingStatus);

    /// <summary>
    /// A property in the running application.
    /// </summary>
    /// <param name="property">The property.</param>
    public static ElementProperty ToProperty(this InspectionProperty property) => new(
        property.Name,
        property.Type,
        property.Value,
        property.ValueSource,
        property.Binding?.Path,
        property.Binding?.Status);
}
