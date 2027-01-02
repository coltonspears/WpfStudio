namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// An element of a window or view, in the designer or in the running application.
/// </summary>
/// <param name="Id">What identifies it until the next drawing or look.</param>
/// <param name="ParentId">The element around it. Null for the outermost.</param>
/// <param name="Type">Its class.</param>
/// <param name="Name">Its name. Empty when it has none.</param>
/// <param name="Bounds">Where it is. Null when it isn't drawn.</param>
/// <param name="Source">Where it is written. Null for parts of templates and of the framework.</param>
public sealed record XamlElement(string Id, string? ParentId, string Type, string Name, ElementBounds? Bounds, ElementSource? Source);
