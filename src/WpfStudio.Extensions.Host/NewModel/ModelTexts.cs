using System.Globalization;
using System.IO;
using System.Text.Json;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// The texts of an extension, which it names as %Name% and keeps in files for each language.
/// </summary>
internal sealed class ModelTexts
{
    private const string FileName = "string-resources.json";

    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads the texts for the user's language.
    /// </summary>
    /// <param name="extension">The id of the extension.</param>
    /// <param name="folder">Its folder.</param>
    public ModelTexts(string extension, string folder)
    {
        Extension = extension;
        var texts = Path.Combine(folder, ".vsextension");
        var language = CultureInfo.CurrentUICulture;

        // What the more exact language says comes last and wins.
        Read(Path.Combine(texts, FileName));
        Read(Path.Combine(texts, language.TwoLetterISOLanguageName, FileName));
        Read(Path.Combine(texts, language.Name, FileName));
    }

    /// <summary>
    /// The id of the extension.
    /// </summary>
    public string Extension { get; }

    /// <summary>
    /// The text to show.
    /// </summary>
    /// <param name="text">A text, or the name of one between percent signs.</param>
    public string Of(string? text)
    {
        if (text is not ['%', .. var name, '%'])
        {
            return text ?? "";
        }

        return _texts.GetValueOrDefault(name, name);
    }

    private void Read(string file)
    {
        if (!File.Exists(file))
        {
            return;
        }

        foreach (var (name, text) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file), JsonSerializerOptions.Web) ?? [])
        {
            _texts[name] = text;
        }
    }
}
