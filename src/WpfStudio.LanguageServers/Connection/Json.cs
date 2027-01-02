using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace WpfStudio.LanguageServers.Connection;

/// <summary>
/// Turns the protocol's messages into objects and back.
/// </summary>
internal static class Json
{
    private static readonly JsonSerializer s_serializer = JsonSerializer.Create(new JsonSerializerSettings
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
        NullValueHandling = NullValueHandling.Ignore
    });

    /// <summary>
    /// Writes an object.
    /// </summary>
    /// <param name="value">The object.</param>
    public static JToken Write(object value) => value as JToken ?? JToken.FromObject(value, s_serializer);

    /// <summary>
    /// Reads an object.
    /// </summary>
    /// <typeparam name="T">What it is.</typeparam>
    /// <param name="value">The message, or a part of it.</param>
    /// <returns>The object. Null when there is none.</returns>
    public static T? Read<T>(JToken? value)
        where T : class => IsNothing(value) ? null : value.ToObject<T>(s_serializer);

    /// <summary>
    /// Reads a list, for which a single object can stand as well.
    /// </summary>
    /// <typeparam name="T">What is in it.</typeparam>
    /// <param name="value">The message, or a part of it.</param>
    public static IReadOnlyList<T> ReadAll<T>(JToken? value)
        where T : class
    {
        if (IsNothing(value))
        {
            return [];
        }

        IEnumerable<JToken> items = value is JArray list ? list : [value];

        return [.. items.Select(Read<T>).OfType<T>()];
    }

    /// <summary>
    /// Whether nothing is there.
    /// </summary>
    /// <param name="value">The message, or a part of it.</param>
    public static bool IsNothing([NotNullWhen(false)] JToken? value) => value is null or { Type: JTokenType.Null or JTokenType.Undefined };

    /// <summary>
    /// A part of an object.
    /// </summary>
    /// <param name="value">What may be an object.</param>
    /// <param name="name">The part's name.</param>
    /// <returns>The part. Null when it isn't there or the value isn't an object.</returns>
    public static JToken? Part(this JToken? value, string name) => (value as JObject)?[name] is { Type: not JTokenType.Null } part ? part : null;
}
