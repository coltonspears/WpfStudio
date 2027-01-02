namespace WpfStudio.Bridge;

/// <summary>
/// Where an extension finds out whether it runs in WpfStudio, and what it can use there. In Visual Studio nothing is ever found, so
/// that one extension works in both.
/// </summary>
/// <example>
/// <code>
/// if (WpfStudioIde.Find&lt;IXamlPreviews&gt;() is { } previews)
/// {
///     var picture = await previews.DrawAsync(new XamlPreviewRequest(path));
/// }
/// </code>
/// </example>
public static class WpfStudioIde
{
    private static volatile IReadOnlyList<IStudioFeature> s_features = [];

    /// <summary>
    /// Whether the extension runs in WpfStudio.
    /// </summary>
    public static bool IsRunning => s_features.Count > 0;

    /// <summary>
    /// Finds a feature.
    /// </summary>
    /// <typeparam name="T">The feature, such as <see cref="Xaml.IXamlDesigner"/>.</typeparam>
    /// <returns>Null in Visual Studio, and in a WpfStudio that doesn't have it yet.</returns>
    public static T? Find<T>()
        where T : class, IStudioFeature => s_features.OfType<T>().FirstOrDefault();

    /// <summary>
    /// WpfStudio gives its features here before the first extension runs.
    /// </summary>
    /// <param name="features">The features. None when the window closes.</param>
    internal static void Attach(IReadOnlyList<IStudioFeature> features) => s_features = features;
}
