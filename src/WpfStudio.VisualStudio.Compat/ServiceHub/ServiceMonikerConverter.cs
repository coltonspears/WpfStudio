using System.ComponentModel;
using System.Globalization;

namespace Microsoft.ServiceHub.Framework;

/// <summary>
/// Writes the name of a service as one text, so that it can be a key.
/// </summary>
internal sealed class ServiceMonikerConverter : TypeConverter
{
    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string);

    /// <inheritdoc/>
    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) => destinationType == typeof(string);

    /// <inheritdoc/>
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is not string text)
        {
            return null;
        }

        var parts = text.Split('/', 2);

        return parts.Length == 1 ? new ServiceMoniker(text) : new ServiceMoniker(parts[0], Version.Parse(parts[1]));
    }

    /// <inheritdoc/>
    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (value is not ServiceMoniker moniker)
        {
            return null;
        }

        return moniker.Version is null ? moniker.Name : $"{moniker.Name}/{moniker.Version}";
    }
}
