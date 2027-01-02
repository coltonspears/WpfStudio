namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// A page on the web about an extension.
/// </summary>
/// <param name="Title">What is there.</param>
/// <param name="Icon">The name of WpfStudio's icon for it.</param>
/// <param name="Address">Where it is.</param>
public sealed record GalleryLink(string Title, string Icon, Uri Address);
