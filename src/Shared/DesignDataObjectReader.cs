using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Xml.Linq;

namespace WpfStudio.PreviewData;

/// <summary>
/// Reads a design data file whose root says <c>d:IsDesignTimeCreatable="False"</c>, as data captured from a running
/// application is written when its view model cannot be built from XAML (no parameterless constructor, or properties
/// without a public setter). The file uses ordinary XAML object and property elements; each object is allocated without
/// running any constructor, as the designer's sample data is, and each property's value goes into the field behind it,
/// else through its setter. Lists are created to fit the property. Nothing in the file runs application code except a
/// setter that has no field behind it, a collection's constructor and a type's own value converter. What could not be
/// set is reported, and the rest of the data stays usable.
/// </summary>
internal static class DesignDataObjectReader
{
    public const string DesignNamespace = "http://schemas.microsoft.com/expression/blend/2008";
    public const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string CompatibilityNamespace = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const int MaximumDepth = 64;
    private const int MaximumElements = 20000;

    /// <summary>Whether the file asks to be read without constructors.</summary>
    public static bool IsConstructorFree(XElement root) =>
        root.Attribute(XName.Get("IsDesignTimeCreatable", DesignNamespace)) is { } flag && string.Equals(flag.Value.Trim(), "False", StringComparison.OrdinalIgnoreCase);

    /// <summary>The object the root element describes. <paramref name="resolve"/> turns an element name into its type, or null when it names none.</summary>
    public static object? Read(XElement root, Func<XName, Type?> resolve, ICollection<string> problems)
    {
        var reader = new Reader(resolve, problems);
        return reader.Element(root, 0);
    }

    private sealed class Reader(Func<XName, Type?> resolve, ICollection<string> problems)
    {
        private int _elements;

        public object? Element(XElement element, int depth)
        {
            if (++_elements > MaximumElements || depth > MaximumDepth)
            {
                Problem("The file is larger or deeper than design data is read; the rest was left out.");
                return null;
            }
            if (element.Name == XName.Get("Null", XamlNamespace)) return null;
            var type = resolve(element.Name);
            if (type is null)
            {
                Problem($"'{element.Name.LocalName}' names no type the project's build contains.");
                return null;
            }
            bool plain = !element.Elements().Any() && !Attributes(element).Any();
            if (plain && IsText(type)) return Convert(element.Value, type, element.Name.LocalName);
            object instance;
            try
            {
                instance = Create(type);
            }
            // Allocation runs the type's static constructor, which is project code.
            catch (Exception exception)
            {
                Problem($"{type.Name} could not be created: {exception.GetBaseException().Message}");
                return null;
            }
            foreach (var attribute in Attributes(element))
            {
                string name = attribute.Name.LocalName;
                if (name.Contains('.'))
                {
                    Problem($"{type.Name}: attached property '{name}' is not design data and was skipped.");
                    continue;
                }
                if (Property(type, name) is not { } property)
                {
                    Problem($"{type.Name} has no public property '{name}'.");
                    continue;
                }
                string text = attribute.Value;
                if (text.Trim() == "{x:Null}")
                {
                    Assign(instance, type, property, null);
                    continue;
                }
                if (text.StartsWith("{}", StringComparison.Ordinal)) text = text.Substring(2);
                else if (text.StartsWith('{'))
                {
                    Problem($"{type.Name}.{name}: markup extensions are not read in design data; the value was skipped.");
                    continue;
                }
                if (TryConvert(text, property.PropertyType, $"{type.Name}.{name}", out object? value)) Assign(instance, type, property, value);
            }
            foreach (var child in element.Elements())
            {
                string local = child.Name.LocalName;
                int dot = local.LastIndexOf('.');
                if (dot < 0)
                {
                    Problem($"{type.Name}: content without a property element is not read; '{local}' was skipped.");
                    continue;
                }
                string name = local.Substring(dot + 1);
                if (Property(type, name) is not { } property)
                {
                    Problem($"{type.Name} has no public property '{name}'.");
                    continue;
                }
                if (IsSequence(property.PropertyType))
                {
                    if (List(property.PropertyType, child, depth, $"{type.Name}.{name}") is { } list) Assign(instance, type, property, list);
                    continue;
                }
                var values = child.Elements().ToArray();
                if (values.Length != 1)
                {
                    Problem($"{type.Name}.{name} holds {values.Length} values; one was expected.");
                    continue;
                }
                Assign(instance, type, property, Element(values[0], depth + 1));
            }
            return instance;
        }

        /// <summary>A collection of the property's type holding the items, or null when none can be made.</summary>
        private object? List(Type declared, XElement container, int depth, string member)
        {
            Type itemType = ItemType(declared) ?? typeof(object);
            var items = new List<object?>();
            foreach (var child in container.Elements())
            {
                object? item = Element(child, depth + 1);
                if (item is null ? itemType.IsValueType && Nullable.GetUnderlyingType(itemType) is null : !itemType.IsInstanceOfType(item))
                {
                    Problem($"{member}: an item of the wrong type was left out.");
                    continue;
                }
                items.Add(item);
            }
            try
            {
                if (declared.IsArray)
                {
                    var array = Array.CreateInstance(itemType, items.Count);
                    for (int index = 0; index < items.Count; index++) array.SetValue(items[index], index);
                    return array;
                }
                Type observable = typeof(ObservableCollection<>).MakeGenericType(itemType), list = typeof(List<>).MakeGenericType(itemType);
                if (declared.IsInterface || declared.IsAbstract)
                {
                    foreach (Type candidate in new[] { observable, list })
                        if (declared.IsAssignableFrom(candidate)) return Fill(Activator.CreateInstance(candidate)!, itemType, items);
                }
                else if (declared.GetConstructor(Type.EmptyTypes) is not null
                    && (typeof(IList).IsAssignableFrom(declared) || typeof(ICollection<>).MakeGenericType(itemType).IsAssignableFrom(declared)))
                    return Fill(Activator.CreateInstance(declared)!, itemType, items);
                else
                {
                    // ReadOnlyCollection<T>, ReadOnlyObservableCollection<T> and the like wrap a list handed to their constructor.
                    foreach (Type inner in new[] { observable, list })
                        if (declared.GetConstructors().Any(constructor => constructor.GetParameters() is { Length: 1 } parameters && parameters[0].ParameterType.IsAssignableFrom(inner)))
                            return Activator.CreateInstance(declared, Fill(Activator.CreateInstance(inner)!, itemType, items));
                }
            }
            // A collection's constructor or Add is project code for a project's own collection class.
            catch (Exception exception)
            {
                Problem($"{member}: the list could not be filled ({exception.GetBaseException().Message}).");
                return null;
            }
            Problem($"{member}: no list of type {declared.Name} can be created for the design data.");
            return null;
        }

        private static object Fill(object collection, Type itemType, List<object?> items)
        {
            if (collection is IList list)
            {
                foreach (object? item in items) list.Add(item);
                return collection;
            }
            var add = typeof(ICollection<>).MakeGenericType(itemType).GetMethod("Add")!;
            foreach (object? item in items) add.Invoke(collection, [item]);
            return collection;
        }

        private void Assign(object instance, Type type, PropertyInfo property, object? value)
        {
            Type target = property.PropertyType;
            if (value is null ? target.IsValueType && Nullable.GetUnderlyingType(target) is null : !target.IsInstanceOfType(value))
            {
                Problem($"{type.Name}.{property.Name} does not take that value.");
                return;
            }
            try
            {
                // The field is preferred: no constructor ran, so a setter may meet fields it expects to be set up.
                if (BackingField(property) is { } field) field.SetValue(instance, value);
                else if (property.SetMethod is not null) property.SetValue(instance, value);
                else Problem($"{type.Name}.{property.Name} is computed or has no field to hold the value; it shows what the other values make of it.");
            }
            // A setter is project code and can fail in any way, most often for want of what the constructor would have set up.
            catch (Exception exception)
            {
                Problem($"{type.Name}.{property.Name} could not be set: {exception.GetBaseException().Message}");
            }
        }

        private object? Convert(string text, Type type, string member) => TryConvert(text, type, member, out object? value) ? value : null;

        private bool TryConvert(string text, Type type, string member, out object? value)
        {
            value = null;
            if (type == typeof(string) || type == typeof(object))
            {
                value = text;
                return true;
            }
            try
            {
                // As XAML reads a date: a time written with Z or an offset keeps its kind.
                Type core = Nullable.GetUnderlyingType(type) ?? type;
                if (core == typeof(DateTime) && text.Trim().Length > 0)
                {
                    value = DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                    return true;
                }
                if (core == typeof(DateTimeOffset) && text.Trim().Length > 0)
                {
                    value = DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
                    return true;
                }
                var converter = TypeDescriptor.GetConverter(type);
                if (!converter.CanConvertFrom(typeof(string)))
                {
                    Problem($"{member}: {type.Name} cannot be written as text.");
                    return false;
                }
                value = converter.ConvertFromString(null, CultureInfo.InvariantCulture, text);
                return true;
            }
            // Converters report bad text with whatever exception they like; the value is simply left out.
            catch (Exception exception)
            {
                Problem($"{member}: '{Shorten(text)}' is not a {type.Name} ({exception.GetBaseException().Message}).");
                return false;
            }
        }

        private void Problem(string text)
        {
            if (problems.Count < 50) problems.Add(text);
        }
    }

    /// <summary>The attributes that are property values: not namespace declarations, x:, d:, mc: or xml: attributes.</summary>
    private static IEnumerable<XAttribute> Attributes(XElement element) => element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration
        && attribute.Name.NamespaceName is not (XamlNamespace or DesignNamespace or CompatibilityNamespace or "http://www.w3.org/XML/1998/namespace"));

    /// <summary>Types an element writes as its text: strings, numbers, enumeration members, dates and the like.</summary>
    private static bool IsText(Type type) => type == typeof(string) || type.IsPrimitive || type.IsEnum || type == typeof(decimal) || type == typeof(DateTime)
        || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(Guid) || type == typeof(Uri)
        || !type.IsClass && !type.IsInterface && TypeDescriptor.GetConverter(type) is var converter && converter.GetType() != typeof(TypeConverter) && converter.CanConvertFrom(typeof(string));

    private static bool IsSequence(Type type) => type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);

    private static object Create(Type type)
    {
        if (type.IsAbstract || type.IsInterface || type.ContainsGenericParameters) throw new InvalidOperationException("it is abstract.");
        if (type.IsValueType) return Activator.CreateInstance(type)!;
        object instance = Uninitialized(type);
        // The object never ran a constructor, so a finalizer would see fields no code initialized.
        GC.SuppressFinalize(instance);
        return instance;
    }

#if NETFRAMEWORK
    private static object Uninitialized(Type type) => System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
#else
    private static object Uninitialized(Type type) => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
#endif

    /// <summary>The public instance property of that name, the most derived one where a derived class hides a base's.</summary>
    private static PropertyInfo? Property(Type type, string name)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
            if (current.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { } property && property.GetIndexParameters().Length == 0)
                return property;
        return null;
    }

    /// <summary>The field a property stores its value in: the compiler's for an auto-property, or one that follows a common naming convention.</summary>
    internal static FieldInfo? BackingField(PropertyInfo property)
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        Type? type = property.DeclaringType;
        if (type is null) return null;
        string name = property.Name;
        if (type.GetField("<" + name + ">k__BackingField", Flags) is { } generated) return generated;
        string camel = char.ToLowerInvariant(name[0]) + name.Substring(1);
        foreach (string candidate in new[] { "_" + camel, camel, "m_" + camel, "_" + name, "m_" + name, name + "@" })
            if (candidate != name && type.GetField(candidate, Flags) is { IsLiteral: false, IsStatic: false } field && field.FieldType == property.PropertyType) return field;
        return null;
    }

    /// <summary>The T of the one IEnumerable&lt;T&gt; a collection implements, or null for an untyped or ambiguous sequence.</summary>
    private static Type? ItemType(Type type)
    {
        if (type.IsArray) return type.GetElementType();
        var sequences = type.GetInterfaces().Concat(new[] { type }).Where(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            .Select(candidate => candidate.GetGenericArguments()[0]).Distinct().ToArray();
        return sequences.Length == 1 && !sequences[0].IsGenericParameter ? sequences[0] : null;
    }

    private static string Shorten(string text) => text.Length <= 60 ? text : text.Remove(60) + "…";
}
