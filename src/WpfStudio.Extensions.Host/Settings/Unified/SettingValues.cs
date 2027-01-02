using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// Turns the values of settings into what extensions ask for, and checks them.
/// </summary>
internal static class SettingValues
{
    private static readonly JsonSerializerOptions s_options = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Reads a value.
    /// </summary>
    /// <param name="json">The value as JSON.</param>
    /// <param name="type">What the extension asks for.</param>
    /// <param name="value">The value. Null if it can't be read as that.</param>
    /// <returns>Whether it can.</returns>
    public static bool TryRead(string json, Type type, out object? value)
    {
        try
        {
            value = JsonSerializer.Deserialize(json, type, s_options);

            return value is not null;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException)
        {
            value = null;

            return false;
        }
    }

    /// <summary>
    /// Writes a value.
    /// </summary>
    /// <typeparam name="T">What the extension has.</typeparam>
    /// <param name="value">The value.</param>
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, s_options);

    /// <summary>
    /// Says what is wrong with a value.
    /// </summary>
    /// <param name="setting">The setting that is to have it.</param>
    /// <param name="json">The value as JSON.</param>
    /// <returns>Empty if nothing is.</returns>
    public static string ProblemOf(DeclaredSetting setting, string json)
    {
        using var value = JsonDocument.Parse(json);
        var kind = value.RootElement.ValueKind;
        var number = kind == JsonValueKind.Number ? value.RootElement.GetDouble() : (double?)null;
        if (!Fits(setting.Kind, kind, number))
        {
            return setting.Kind switch
            {
                SettingKind.Whole  => "This has to be a whole number.",
                SettingKind.Number => "This has to be a number.",
                _                  => "This is of the wrong kind."
            };
        }

        if (setting.Choices.Count > 0 && setting.Choices.All(choice => choice.Value != json))
        {
            return $"This has to be one of: {string.Join(", ", setting.Choices.Select(choice => choice.Title))}.";
        }

        if (number < setting.Minimum)
        {
            return $"This has to be at least {setting.Minimum}.";
        }

        return number > setting.Maximum ? $"This can't be more than {setting.Maximum}." : "";
    }

    private static bool Fits(SettingKind wanted, JsonValueKind kind, double? number) => wanted switch
    {
        SettingKind.Switch => kind is JsonValueKind.True or JsonValueKind.False,
        SettingKind.Text   => kind == JsonValueKind.String,
        SettingKind.Whole  => number is { } whole && double.IsInteger(whole),
        SettingKind.Number => number is not null,
        _                  => true
    };
}
