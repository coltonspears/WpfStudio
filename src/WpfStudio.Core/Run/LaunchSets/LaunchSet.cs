using System.Text.Json.Serialization;

namespace WpfStudio.Core.Run.LaunchSets;

/// <summary>What Run and Debug do with one project of a launch set.</summary>
public enum LaunchAction
{
    /// <summary>The project is listed but not started.</summary>
    None,
    /// <summary>Started under the debugger by Start debugging (F5), and without it by Run without debugging (Ctrl+F5).</summary>
    Start,
    /// <summary>Always started without the debugger.</summary>
    StartWithoutDebugging,
}

/// <summary>
/// One project of a launch set. <paramref name="Project"/> is the project file relative to the workspace's folder, with
/// forward slashes, so that a set survives the repository being cloned somewhere else. A null profile or framework is the
/// project's own default.
/// </summary>
public sealed record LaunchSetEntry(string Project, LaunchAction Action = LaunchAction.None, string? LaunchProfile = null, string? TargetFramework = null);

/// <summary>A named, ordered list of projects that Run and Debug start together, in this order.</summary>
public sealed record LaunchSet(string Name, IReadOnlyList<LaunchSetEntry> Entries);

/// <summary>
/// An entry as it applies to the workspace that is open: its full project path, and whether that project is still one the
/// workspace can run. A missing entry is kept, so that a project unloaded for a while comes back with its settings.
/// </summary>
public sealed record LaunchSetItem(LaunchSetEntry Entry, string ProjectPath, bool IsMissing)
{
    public string Name => Path.GetFileNameWithoutExtension(ProjectPath);
    public bool Starts => Entry.Action != LaunchAction.None;
}

/// <summary>The launch sets kept for one workspace, and the one Run and Debug use, if any.</summary>
public sealed record LaunchSetDocument(IReadOnlyList<LaunchSet> Sets, string? Chosen = null)
{
    public static LaunchSetDocument Empty { get; } = new([]);

    /// <summary>The chosen set, or null when Run and Debug start the single startup project.</summary>
    [JsonIgnore]
    public LaunchSet? ChosenSet => Chosen is null ? null : Find(Chosen);

    public LaunchSet? Find(string name) => Sets.FirstOrDefault(set => set.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds <paramref name="set"/>, replacing a set of the same name where it was, and chooses it.</summary>
    public LaunchSetDocument SaveAndChoose(LaunchSet set)
    {
        var sets = Sets.ToList();
        var index = sets.FindIndex(existing => existing.Name.Equals(set.Name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) sets[index] = set; else sets.Add(set);
        return new(sets, set.Name);
    }

    /// <summary>Removes the named set; when it was chosen, Run and Debug go back to the single startup project.</summary>
    public LaunchSetDocument Delete(string name) => new(Sets.Where(set => !set.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray(),
        Chosen is not null && Chosen.Equals(name, StringComparison.OrdinalIgnoreCase) ? null : Chosen);

    public LaunchSetDocument Choose(string? name) => new(Sets, name is not null && Find(name) is { } set ? set.Name : null);
}
