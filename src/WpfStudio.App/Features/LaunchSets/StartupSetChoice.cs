namespace WpfStudio.App.Features.LaunchSets;

/// <summary>
/// An item of the startup project dropdown that is not a project: the launch set Run and Debug start, shown by its name while it
/// is chosen, or the last item, which opens the launch set editor. <see cref="Name"/> is what the dropdown shows, as it shows a
/// project's name.
/// </summary>
public sealed class StartupSetChoice(string name, bool opensEditor)
{
    public string Name { get; } = name;
    public bool OpensEditor { get; } = opensEditor;
    public override string ToString() => Name;
}
