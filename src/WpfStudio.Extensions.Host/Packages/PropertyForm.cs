using System.ComponentModel;
using WpfStudio.Extensibility.Contributions.Settings;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Makes a settings page from the properties of an object, as the property grid of Visual Studio would show them.
/// </summary>
internal static class PropertyForm
{
    /// <summary>
    /// Makes the page.
    /// </summary>
    /// <param name="target">The object with the settings.</param>
    /// <returns>The page, or null when a setting needs an editor of its own.</returns>
    public static SettingsForm? Of(object target)
    {
        var properties = TypeDescriptor
            .GetProperties(target)
            .Cast<PropertyDescriptor>()
            .Where(property => property.IsBrowsable)
            .ToList();
        if (properties.Any(property => !CanBeTyped(property)))
        {
            return null;
        }

        return new SettingsForm([..
            from property in properties
            orderby property.DisplayName
            group SettingOf(target, property) by property.Category into category
            orderby category.Key
            select new SettingsGroup(category.Key, [.. category])]);
    }

    private static bool CanBeTyped(PropertyDescriptor property) =>
        property.IsReadOnly || (property.Converter.CanConvertFrom(typeof(string)) && property.Converter.CanConvertTo(typeof(string)));

    private static Setting SettingOf(object target, PropertyDescriptor property)
    {
        var value = new PropertyValue(target, property);
        if (property.PropertyType == typeof(bool))
        {
            return new SwitchSetting(value);
        }

        return property.Converter.GetStandardValuesSupported() && property.Converter.GetStandardValuesExclusive() && property.Converter.GetStandardValues() is { } choices
            ? new ChoiceSetting(value, [.. choices.Cast<object?>().Select(choice => property.Converter.ConvertToString(choice) ?? "")])
            : new TextSetting(value);
    }

    private sealed class PropertyValue(object target, PropertyDescriptor property) : ISettingValue
    {
        public string Name => property.DisplayName;

        public string Detail => property.Description;

        public bool CanChange => !property.IsReadOnly;

        public string Text => property.Converter.ConvertToString(property.GetValue(target)) ?? "";

        public string TrySet(string text)
        {
            try
            {
                property.SetValue(target, property.Converter.ConvertFromString(text));

                return "";
            }
            catch (Exception error)
            {
                // Converters and the extension's own setters refuse a value with whatever exception they like.
                return (error.InnerException ?? error).Message;
            }
        }
    }
}
