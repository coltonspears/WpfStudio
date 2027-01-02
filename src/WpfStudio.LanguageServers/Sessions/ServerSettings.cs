using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WpfStudio.LanguageServers.Connection;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// The settings of a server: those that its extension brings, with those of the solution on top.
/// </summary>
internal sealed class ServerSettings
{
    private const string OfSolution = @".vs\VSWorkspaceSettings.json";

    private readonly JObject _all = [];

    private ServerSettings()
    {
    }

    /// <summary>
    /// Reads the settings. A file that can't be read counts as empty.
    /// </summary>
    /// <param name="files">The files that the extension brings.</param>
    /// <param name="root">The folder of the solution. Null when none is open.</param>
    public static ServerSettings Read(IReadOnlyList<string> files, string? root)
    {
        var settings = new ServerSettings();
        foreach (var file in root is null ? files : files.Append(Path.Combine(root, OfSolution)))
        {
            settings.Add(file);
        }

        return settings;
    }

    /// <summary>
    /// The settings whose names begin with something.
    /// </summary>
    /// <param name="section">The beginning, such as "foo.lint". Null or empty for everything.</param>
    /// <returns>The settings. Null when there are none.</returns>
    public JToken? Find(string? section) =>
        string.IsNullOrEmpty(section) ? _all : section.Split('.').Aggregate((JToken?)_all, static (part, name) => part.Part(name));

    /// <summary>
    /// The settings of several beginnings in one object.
    /// </summary>
    /// <param name="sections">The beginnings.</param>
    public JObject Pick(IReadOnlyList<string> sections)
    {
        var picked = new ServerSettings();
        foreach (var section in sections)
        {
            if (Find(section) is { } part)
            {
                picked.Set(section, part.DeepClone());
            }
        }

        return picked._all;
    }

    private void Add(string file)
    {
        try
        {
            foreach (var setting in JObject.Parse(File.ReadAllText(file)).Properties())
            {
                Set(setting.Name, setting.Value.DeepClone());
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // There is none as a rule, and a broken one must not keep the server from starting.
        }
    }

    // "foo.lint.level" becomes the setting "level" in "lint" in "foo", which is how servers read it.
    private void Set(string name, JToken value)
    {
        var parts = name.Split('.');
        var at = _all;
        foreach (var part in parts[..^1])
        {
            if (at[part] is not JObject inner)
            {
                inner = [];
                at[part] = inner;
            }

            at = inner;
        }

        if (at[parts.Last()] is JObject before && value is JObject after)
        {
            before.Merge(after);
        }
        else
        {
            at[parts.Last()] = value;
        }
    }
}
