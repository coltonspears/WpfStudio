namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Finds the compiled XAML of an assembly.
/// </summary>
internal static class CompiledXaml
{
    /// <summary>
    /// The compiled XAML files in a resource. WPF keeps them all in the one named after the assembly.
    /// </summary>
    public static IEnumerable<byte[]> In(EmbeddedResource resource) =>
        resource.Name.EndsWith(".g.resources", StringComparison.OrdinalIgnoreCase)
            ? ResourceTable
                .ReadBinary(resource)
                .Where(entry => entry.Name.EndsWith(".baml", StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.Content)
            : [];
}
