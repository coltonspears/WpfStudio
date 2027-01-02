using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// Settings of an extension in a file of their own.
/// </summary>
/// <typeparam name="T">The settings.</typeparam>
internal sealed class StudioSettings<T> : IOptions<T>
    where T : class, new()
{
    private static readonly JsonSerializerOptions s_format = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _file;
    private readonly Lazy<T> _value;

    /// <summary>
    /// Names the file. It is read when the settings are used for the first time.
    /// </summary>
    /// <param name="folder">The folder for the data of extensions.</param>
    /// <param name="extension">The extension's id.</param>
    public StudioSettings(string folder, string extension)
    {
        _file = Path.Combine(folder, "settings", extension, typeof(T).FullName + ".json");
        _value = new Lazy<T>(Read);
    }

    /// <inheritdoc/>
    public T Value => _value.Value;

    /// <summary>
    /// The settings once more, to change without anybody seeing it.
    /// </summary>
    public T Copy() => Parse(JsonSerializer.Serialize(Value, s_format));

    /// <summary>
    /// Takes over changed settings and writes them down.
    /// </summary>
    /// <param name="changed">The settings.</param>
    public void Save(T changed)
    {
        // Everybody holds the same object, so it has to stay.
        foreach (var property in typeof(T).GetProperties().Where(property => property.GetMethod is { IsPublic: true } && property.SetMethod is { IsPublic: true }))
        {
            property.SetValue(Value, property.GetValue(changed));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_file) ?? "");
        var text = JsonSerializer.Serialize(Value, s_format);
        var unfinished = _file + ".new";
        File.WriteAllText(unfinished, text);
        File.Move(unfinished, _file, overwrite: true);
    }

    private static T Parse(string text) => JsonSerializer.Deserialize<T>(text, s_format) ?? new T();

    private T Read()
    {
        try
        {
            return File.Exists(_file) ? Parse(File.ReadAllText(_file)) : new T();
        }
        catch (JsonException)
        {
            // An update of the extension can have changed the settings so much that the old ones don't fit any more.
            return new T();
        }
    }
}
