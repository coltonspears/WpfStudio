using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Wpf.Usage;

/// <summary>A description of a property for the page about a control.</summary>
public sealed record UsagePropertyNote(string Name, string Description);

/// <summary>
/// How the use of a view or control is shown: what is said and done, step by step. It is kept beside the video it makes,
/// so the video can be made again after the control has changed.
/// </summary>
/// <param name="View">The view's path, or that of the view a control was shown from, relative to the folder that has docs/controls, with forward slashes.</param>
/// <param name="Sample">Markup that shows a control which has no view of its own; null shows the view.</param>
/// <param name="Control">The full type name of the control <paramref name="Sample"/> shows; null for a view.</param>
/// <param name="Summary">What the control is for, as Markdown.</param>
/// <param name="Width">The size the view is shown at, with <paramref name="Height"/>; null is its own.</param>
/// <param name="Voice">The name of the voice that reads the narration; null is the voice Windows is set to, "" is no voice.</param>
public sealed record UsageScript(string Title, IReadOnlyList<PreviewDemoStep> Steps, string? View = null, string? Sample = null, string? Summary = null,
    string? Voice = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] bool Captions = true, bool Dark = false, IReadOnlyList<UsagePropertyNote>? Properties = null,
    double? Width = null, double? Height = null, string? Control = null)
{
    public int Version { get; init; } = 1;

    /// <summary>Whether both say and do the same. The size of the view is left out: it changes with every drag of a border.</summary>
    public bool SaysTheSameAs(UsageScript other) => Text(this) == Text(other);

    private static string Text(UsageScript script) => JsonSerializer.Serialize(script with { Width = null, Height = null }, Json);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>The script in <paramref name="path"/>, or null when there is none.</summary>
    /// <exception cref="InvalidDataException">The file is not a script.</exception>
    public static async Task<UsageScript?> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return null;
        try
        {
            string text = await SharedFile.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var script = JsonSerializer.Deserialize<UsageScript>(text, Json);
            if (script is not { Title: not null, Steps: not null } || script.Steps.Any(step => step is null)) throw new InvalidDataException($"{Path.GetFileName(path)} has no title or no steps.");
            if (script.Version > 1) throw new InvalidDataException($"{Path.GetFileName(path)} was written by a later version of WpfStudio.");
            // A step may leave its narration out, which the reader gives back as null.
            return script with { Steps = [.. script.Steps.Select(step => step.Narration is null ? step with { Narration = "" } : step)] };
        }
        catch (JsonException exception) { throw new InvalidDataException($"{Path.GetFileName(path)} is not a usage script: {exception.Message}", exception); }
    }

    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // The place of a voice file made for one recording means nothing to the next.
        var kept = this with { Steps = [.. Steps.Select(step => step.AudioPath is { } audio && !File.Exists(audio) ? step with { AudioPath = null } : step)] };
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(kept, Json) + Environment.NewLine, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
    }
}
