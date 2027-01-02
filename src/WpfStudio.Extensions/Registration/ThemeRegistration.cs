namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A color theme.
/// </summary>
/// <param name="Id">The theme's GUID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Categories">The packed colors of each category, by the category's name.</param>
public sealed record ThemeRegistration(Guid Id, string Name, IReadOnlyDictionary<string, byte[]> Categories)
{
    /// <summary>
    /// The id of the theme whose colors stand in for those it leaves out. Empty when it names none.
    /// </summary>
    public Guid Base { get; init; }
}
