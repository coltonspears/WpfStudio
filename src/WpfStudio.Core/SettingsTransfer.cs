using System.Text.Json;
using System.Text.Json.Nodes;

namespace WpfStudio.Core;

/// <summary>
/// Settings in a file of their own, to give to another computer or colleague. What belongs to this computer stays out of it: the
/// solutions and folders used here, the proxy with its password, and the folders searched for assemblies.
/// </summary>
public static class SettingsTransfer
{
    private const string Format = "WpfStudio settings";
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true
    };

    private static readonly string[] Personal =
    [
        nameof(StudioSettings.RecentWorkspaces),
        nameof(StudioSettings.OpenDocuments),
        nameof(StudioSettings.WorkspacePath),
        nameof(StudioSettings.Configuration),
        nameof(StudioSettings.StartupProject),
        nameof(StudioSettings.CloneFolder),
        nameof(StudioSettings.Network),
        nameof(StudioSettings.Symbols)
    ];

    public static string Export(StudioSettings settings)
    {
        var content = JsonSerializer.SerializeToNode(settings)!.AsObject();
        foreach (var name in Personal) content.Remove(name);
        var file = new JsonObject
        {
            ["Format"] = Format,
            ["Version"] = 1,
            ["Settings"] = content
        };
        return file.ToJsonString(Indented);
    }

    /// <summary>
    /// The settings of an exported file, with those that belong to this computer taken from <paramref name="current"/>. A setting the
    /// file does not have, because an older version wrote it, gets its default.
    /// </summary>
    /// <exception cref="InvalidDataException">The file holds something else.</exception>
    public static StudioSettings Import(string json, StudioSettings current)
    {
        StudioSettings? read;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject file || (string?)file["Format"] != Format || file["Settings"] is not JsonObject content)
                throw new InvalidDataException("This file holds no exported WpfStudio settings.");
            read = content.Deserialize<StudioSettings>();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The settings in this file cannot be read: " + exception.Message, exception);
        }
        // Written by hand, a part can be null.
        return (read ?? new()) with
        {
            Theme = read?.Theme is "Light" ? "Light" : "Dark",
            Editor = read?.Editor ?? new(),
            CodeAssist = read?.CodeAssist ?? new(),
            Debugging = read?.Debugging ?? new(),
            RecentWorkspaces = current.RecentWorkspaces,
            OpenDocuments = current.OpenDocuments,
            WorkspacePath = current.WorkspacePath,
            Configuration = current.Configuration,
            StartupProject = current.StartupProject,
            CloneFolder = current.CloneFolder,
            Network = current.Network,
            Symbols = current.Symbols
        };
    }
}
