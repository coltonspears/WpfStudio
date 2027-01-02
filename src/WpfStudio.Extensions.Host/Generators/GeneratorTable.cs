using System.IO;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.Generators;

/// <summary>
/// Knows the custom tools from what extensions register.
/// </summary>
internal sealed class GeneratorTable : IGeneratorTable, IExtensionListener
{
    // Under these ids extensions register tools for a language: the project system's own, and the one of SDK-style projects.
    private static readonly Dictionary<string, IReadOnlyList<Guid>> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        [".csproj"] = [new("FAE04EC1-301F-11D3-BF4B-00C04F79EFBC"), new("9A19103F-16F7-4668-BE54-9A1E7A4F7556")],
        [".vbproj"] = [new("164B10B9-B200-11D0-8C61-00A0C91E29D5"), new("778DAE3C-4631-46EA-AA77-85C1314464D9")]
    };

    private readonly List<KnownGenerator> _generators = [];

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, ExtensionLoadContext context)
    {
        var classes = extension.Registration.Classes.ToDictionary(item => item.Id);
        foreach (var generator in extension.Registration.Generators)
        {
            if (classes.TryGetValue(generator.ClassId, out var known))
            {
                _generators.Add(new KnownGenerator(generator.Name, generator.ProjectType, () => context.LoadOwn(known.Assembly).GetType(known.ClassName, throwOnError: true)));
            }
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> NamesFor(string project) =>
    [
        .. For(project)
            .Select(generator => generator.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
    ];

    /// <inheritdoc/>
    public IVsSingleFileGenerator? Create(string name, string project) =>
        For(project).FirstOrDefault(generator => generator.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Load() is { } type
            ? Activator.CreateInstance(type) as IVsSingleFileGenerator ?? throw new InvalidCastException($"{type.FullName} is registered as a custom tool but isn't one.")
            : null;

    private IEnumerable<KnownGenerator> For(string project) => Languages.TryGetValue(Path.GetExtension(project), out var ids)
        ? _generators.Where(generator => ids.Contains(generator.Language))
        : [];

    private sealed record KnownGenerator(string Name, Guid Language, Func<Type?> Load);
}
