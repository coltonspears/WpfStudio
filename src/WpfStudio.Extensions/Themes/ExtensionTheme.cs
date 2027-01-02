using WpfStudio.Extensions.Registration;

namespace WpfStudio.Extensions.Themes;

/// <summary>
/// A color theme that an extension brings.
/// </summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Base">The id of the theme whose colors stand in for those it leaves out. Empty when it names none.</param>
/// <param name="Colors">Its colors.</param>
public sealed record ExtensionTheme(Guid Id, string Name, Guid Base, IReadOnlyList<ThemeColor> Colors)
{
    /// <summary>
    /// The theme that a package registers.
    /// </summary>
    /// <param name="registration">What it registers.</param>
    public static ExtensionTheme Of(ThemeRegistration registration) => new(
        registration.Id,
        registration.Name,
        registration.Base,
        [.. registration.Categories.SelectMany(category => ThemeColorReader.Read(category.Key, category.Value))]);
}
