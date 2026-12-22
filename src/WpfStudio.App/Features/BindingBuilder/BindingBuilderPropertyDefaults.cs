using System.ComponentModel;
using System.Windows;
using System.Windows.Data;

namespace WpfStudio.App.Features.BindingBuilder;

/// <summary>
/// How a WPF property binds when Mode and UpdateSourceTrigger are left out, read from its metadata in the framework this process runs on:
/// TextBox.Text is TwoWay and LostFocus, most properties OneWay and PropertyChanged. Only WPF's own types; the project's are not loaded.
/// </summary>
public static class BindingBuilderPropertyDefaults
{
    private static readonly Lazy<Dictionary<string, Type>> Types = new(ReadTypes, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Reads WPF's types once, so the lookup itself is quick; call it off the UI thread.</summary>
    public static void Warm() => _ = Types.Value;

    /// <summary>
    /// The default Mode and UpdateSourceTrigger of <paramref name="property"/>, declared by <paramref name="owner"/> and set on an element of
    /// type <paramref name="element"/> (both WPF local names, such as TextBox, or Grid for Grid.Row); nulls when either is not known.
    /// </summary>
    public static (string? Mode, string? UpdateSourceTrigger) Of(string element, string owner, string property)
    {
        if (!Types.Value.TryGetValue(owner, out var ownerType)) return default;
        var target = Types.Value.GetValueOrDefault(element) ?? ownerType;
        DependencyPropertyDescriptor? descriptor;
        try
        {
            descriptor = DependencyPropertyDescriptor.FromName(property, ownerType, target);
        }
        catch (ArgumentException)
        {
            return default;
        }
        if (descriptor is null) return default;
        if (descriptor.Metadata is not FrameworkPropertyMetadata metadata) return ("OneWay", "PropertyChanged");
        var trigger = metadata.DefaultUpdateSourceTrigger == UpdateSourceTrigger.Default ? UpdateSourceTrigger.PropertyChanged : metadata.DefaultUpdateSourceTrigger;
        return (metadata.BindsTwoWayByDefault ? "TwoWay" : "OneWay", trigger.ToString());
    }

    /// <summary>Public dependency object types of WPF's three assemblies by short name, the shallowest namespace winning a shared name.</summary>
    private static Dictionary<string, Type> ReadTypes()
    {
        var types = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in new[] { typeof(FrameworkElement).Assembly, typeof(UIElement).Assembly, typeof(DependencyObject).Assembly }.Distinct()
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => !type.IsGenericType && type.IsPublic && typeof(DependencyObject).IsAssignableFrom(type) && type.Namespace?.StartsWith("System.Windows", StringComparison.Ordinal) == true)
            .OrderBy(type => type.Namespace!.Split('.').Length).ThenBy(type => type.FullName, StringComparer.Ordinal))
            types.TryAdd(type.Name, type);
        return types;
    }
}
