using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WpfStudio.Extensions.Host.Brokered;

/// <summary>
/// Copies a value into the class that the other side has for it.
/// </summary>
internal static class ValueCopy
{
    /// <summary>
    /// The value as another type. One that fits is given as it is.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="value">The value.</param>
    public static object? To(Type type, object? value)
    {
        if (value is null || type == typeof(void) || type.IsInstanceOfType(value))
        {
            return value;
        }

        // An extension may have changed the settings that are used when none are given.
        var serializer = JsonSerializer.Create();

        return JToken.FromObject(value, serializer).ToObject(type, serializer);
    }
}
