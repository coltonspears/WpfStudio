using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Run.LaunchSets;

namespace WpfStudio.App.Features.LaunchSets;

/// <summary>A choice of the action dropdown: what Run and Debug do with the project, in words.</summary>
public sealed record LaunchActionChoice(LaunchAction Value, string Label);

/// <summary>
/// One project in the launch set editor. Its launch profiles come from the project's launchSettings.json, read as Run reads
/// them; its target frameworks arrive later, from an evaluation in the background, and the dropdown shows only when there
/// is more than one.
/// </summary>
public sealed partial class LaunchSetRowViewModel : ObservableObject
{
    public static IReadOnlyList<LaunchActionChoice> AllActions { get; } =
        [new(LaunchAction.None, "None"), new(LaunchAction.Start, "Start"), new(LaunchAction.StartWithoutDebugging, "Start without debugging")];

    private readonly LaunchSetItem _item;

    public LaunchSetRowViewModel(LaunchSetItem item, string folder, IReadOnlyList<string> profiles)
    {
        _item = item;
        Folder = folder;
        Profiles = profiles;
        Action = item.Entry.Action;
        // A profile renamed or removed since the set was saved falls back to the project's first, as the run toolbar does.
        LaunchProfile = item.Entry.LaunchProfile is { } kept && profiles.Contains(kept) ? kept : profiles.FirstOrDefault();
        TargetFramework = item.Entry.TargetFramework;
        Frameworks = item.Entry.TargetFramework is { } framework ? [framework] : [];
    }

    public IReadOnlyList<LaunchActionChoice> Actions => AllActions;
    public string Name => _item.Name;
    public string ProjectPath => _item.ProjectPath;
    /// <summary>The project's folder relative to the solution's, to tell apart projects of the same name.</summary>
    public string Folder { get; }
    /// <summary>The project is no longer one the workspace can run; the row is kept so that its settings come back with it.</summary>
    public bool IsMissing => _item.IsMissing;
    public IReadOnlyList<string> Profiles { get; }
    public bool HasProfiles => Profiles.Count > 0;

    [ObservableProperty]
    public partial LaunchAction Action { get; set; }

    [ObservableProperty]
    public partial string? LaunchProfile { get; set; }

    [ObservableProperty]
    public partial string? TargetFramework { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFrameworkChoice))]
    public partial IReadOnlyList<string> Frameworks { get; private set; }

    public bool HasFrameworkChoice => Frameworks.Count > 1;

    /// <summary>Shows the frameworks the project builds for, keeping the chosen one when it is still among them.</summary>
    public void SetFrameworks(IReadOnlyList<string> frameworks)
    {
        if (frameworks.Count == 0) return;
        Frameworks = frameworks;
        if (TargetFramework is null || !frameworks.Contains(TargetFramework)) TargetFramework = frameworks.Count > 1 ? frameworks[0] : null;
    }

    public LaunchSetItem ToItem() => _item with { Entry = _item.Entry with { Action = Action, LaunchProfile = LaunchProfile, TargetFramework = TargetFramework } };
}
