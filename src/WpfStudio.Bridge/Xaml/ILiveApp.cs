namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// The WPF application that was started from WpfStudio and runs now, as its Live XAML pane sees it.
/// </summary>
public interface ILiveApp : IStudioFeature
{
    /// <summary>
    /// The elements of its windows.
    /// </summary>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>Null when no application runs that can be looked into.</returns>
    Task<IReadOnlyList<XamlElement>?> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The properties of an element.
    /// </summary>
    /// <param name="elementId">Its <see cref="XamlElement.Id"/>.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>Null when the application has ended or the element is gone.</returns>
    Task<IReadOnlyList<ElementProperty>?> ReadPropertiesAsync(string elementId, CancellationToken cancellationToken = default);
}
