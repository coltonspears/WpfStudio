using Microsoft.Extensions.DependencyInjection;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// Registers what runs extensions made for WpfStudio.
/// </summary>
internal static class StudioEx
{
    /// <summary>
    /// Adds the services.
    /// </summary>
    /// <param name="services">The services.</param>
    public static void AddStudioExtensions(this IServiceCollection services)
    {
        services.AddSingleton<ICodeHelperTable, CodeHelperTable>();
        services.AddSingleton<WindowServices>();
        services.AddSingleton<StudioParts>();
        services.AddSingleton<IExtensionListener, StudioHost>();
    }
}
