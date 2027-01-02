using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// A package with extensions of the newer model. Most have one. One that needs Visual Studio's own process as well as one of its own
/// brings an extension for each.
/// </summary>
/// <param name="index">What it contains.</param>
/// <param name="context">Loads its libraries.</param>
/// <param name="parts">What it needs of WpfStudio.</param>
internal sealed class ModelPackage(ExtensionIndex index, ExtensionLoadContext context, ModelParts parts) : IDisposable
{
    private readonly List<ModelExtension> _extensions = [];

    /// <summary>
    /// Its id.
    /// </summary>
    public string Id => context.Id;

    /// <summary>
    /// Its name.
    /// </summary>
    public string Name => index.Manifest.DisplayName;

    /// <summary>
    /// Loads it, and starts each of its extensions as soon as that wants to be.
    /// </summary>
    public async Task StartAsync()
    {
        var all = await Task.Run(() => ModelTypes.Read(context, index.ModelLibraries));
        foreach (var problem in all.SelectMany(types => types.Problems))
        {
            parts.Troubles.Tell(Name, problem);
        }

        _extensions.AddRange(all.Select(types => new ModelExtension(Name, context, types, parts)));

        // One may ask another for a service as soon as it starts, so all of them are announced first.
        foreach (var extension in _extensions)
        {
            extension.Announce();
        }

        await Task.WhenAll(_extensions.Select(extension => extension.StartAsync()));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var extension in _extensions)
        {
            extension.Dispose();
        }

        _extensions.Clear();
    }
}
