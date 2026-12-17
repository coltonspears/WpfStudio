using System.Collections.Concurrent;
using System.Reflection;
using System.Windows;
using WpfStudio.Core.Wpf.XamlPropertyGrid;

namespace WpfStudio.App.Features.XamlPropertyGrid;

/// <summary>
/// The properties of WPF's own element types, read by reflection from the framework this process runs on, as the XAML completion's
/// fallback does (<see cref="Services.XamlCompletionService"/>). Exact for WPF types, including enumeration values; the project's own types
/// come from the language worker instead. Everything here is read on first use, off the UI thread, and kept.
/// </summary>
public sealed class XamlPropertyGridSchema
{
    private readonly Lazy<Dictionary<string, Type>> _types = new(ReadTypes, LazyThreadSafetyMode.ExecutionAndPublication);
    private readonly ConcurrentDictionary<string, IReadOnlyList<XamlPropertyGridPropertyType>> _properties = new(StringComparer.Ordinal);

    /// <summary>The writable properties of the WPF type with this name; null when WPF has no such element type.</summary>
    public IReadOnlyList<XamlPropertyGridPropertyType>? PropertiesOf(string localName)
    {
        if (_properties.TryGetValue(localName, out var known)) return known;
        if (!_types.Value.TryGetValue(localName, out var type)) return null;
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.CanWrite && property.SetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0
                && property.GetCustomAttribute<ObsoleteAttribute>() is null)
            .DistinctBy(property => property.Name)
            .Select(property => Describe(property.Name, property.PropertyType)).ToArray();
        return _properties.GetOrAdd(localName, properties);
    }

    /// <summary>
    /// The full name and enumeration values of a WPF type known only by its short name, as the language worker describes a member's type
    /// ("HorizontalAlignment", "Brush", "bool?"); null when it is not a type this can name.
    /// </summary>
    public XamlPropertyGridPropertyType? Resolve(string propertyName, string displayType)
    {
        var name = displayType.TrimEnd('?');
        var builtIn = name switch
        {
            "bool" => typeof(bool), "double" => typeof(double), "float" => typeof(float), "int" => typeof(int), "short" => typeof(short),
            "byte" => typeof(byte), "string" => typeof(string), "object" => typeof(object), "decimal" => typeof(decimal), _ => null,
        };
        if (builtIn is not null) return Describe(propertyName, builtIn);
        return _types.Value.TryGetValue(name, out var type) ? Describe(propertyName, type) : null;
    }

    private static XamlPropertyGridPropertyType Describe(string name, Type type)
    {
        var value = Nullable.GetUnderlyingType(type) ?? type;
        return new(name, value.FullName, value.IsEnum ? Enum.GetNames(value) : null);
    }

    /// <summary>Public non-generic types of WPF's three assemblies by short name; element types win over others that share a name.</summary>
    private static Dictionary<string, Type> ReadTypes()
    {
        var types = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in new[] { typeof(FrameworkElement).Assembly, typeof(UIElement).Assembly, typeof(DependencyObject).Assembly }.Distinct()
            .SelectMany(assembly => assembly.GetExportedTypes()).Where(type => !type.IsGenericType && type.IsPublic && type.Namespace?.StartsWith("System.Windows", StringComparison.Ordinal) == true)
            .OrderBy(type => typeof(DependencyObject).IsAssignableFrom(type) ? 0 : 1).ThenBy(type => type.Namespace!.Split('.').Length).ThenBy(type => type.FullName, StringComparer.Ordinal))
            types.TryAdd(type.Name, type);
        return types;
    }
}
