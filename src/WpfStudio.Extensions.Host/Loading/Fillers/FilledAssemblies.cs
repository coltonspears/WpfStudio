using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// Visual Studio's assemblies as one extension sees them, where it uses types that WpfStudio doesn't have. With a filler in
/// its place, such a type costs only the feature that needs it. Without one, .NET can't read the list of the extension's own
/// types, and many extensions go through that list when they start.
/// </summary>
/// <param name="standIns">Makes the assemblies.</param>
/// <param name="libraries">The extension's libraries. They are listed when the first one asks for one of Visual Studio's.</param>
internal sealed class FilledAssemblies(IStandInAssemblies standIns, IEnumerable<string> libraries)
{
    private readonly Lazy<IReadOnlyDictionary<string, byte[]>> _images = new(() => standIns.FillUp(libraries));
    private readonly ConcurrentDictionary<string, Lazy<Assembly>> _loaded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Finds an assembly that was filled up for the extension.
    /// </summary>
    /// <param name="name">The assembly's name.</param>
    /// <param name="context">Loads it.</param>
    /// <returns>The assembly, or null when WpfStudio has all that the extension uses of it.</returns>
    public Assembly? Find(string name, AssemblyLoadContext context)
    {
        if (!_images.Value.TryGetValue(name, out var image))
        {
            return null;
        }

        return _loaded.GetOrAdd(name, _ => new Lazy<Assembly>(() => Load(image, context))).Value;
    }

    private static Assembly Load(byte[] image, AssemblyLoadContext context)
    {
        using var stream = new MemoryStream(image);

        return context.LoadFromStream(stream);
    }
}
