namespace WpfStudio.Extensions.Settings;

/// <summary>
/// Settings that belong together, as their extension describes them.
/// </summary>
/// <param name="Id">The part that the names of its settings begin with.</param>
/// <param name="Title">What the user reads.</param>
/// <param name="Settings">Its settings in the order in which they are shown.</param>
public sealed record DeclaredCategory(string Id, string Title, IReadOnlyList<DeclaredSetting> Settings);
