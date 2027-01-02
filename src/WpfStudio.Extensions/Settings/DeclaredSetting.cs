namespace WpfStudio.Extensions.Settings;

/// <summary>
/// A setting as its extension describes it. Values are kept as JSON, the form in which the extension writes them.
/// </summary>
/// <param name="Id">Its name among all settings, such as <c>languages.fsharp.interactive.showTimings</c>.</param>
/// <param name="Kind">What it holds.</param>
public sealed record DeclaredSetting(string Id, SettingKind Kind)
{
    /// <summary>
    /// What the user reads.
    /// </summary>
    public string Title { get; init; } = Id;

    /// <summary>
    /// What it does.
    /// </summary>
    public string Detail { get; init; } = "";

    /// <summary>
    /// Its value as long as the user hasn't changed it.
    /// </summary>
    public required string Default { get; init; }

    /// <summary>
    /// The only values it can have. Empty if there is no such limit.
    /// </summary>
    public IReadOnlyList<SettingChoice> Choices { get; init; } = [];

    /// <summary>
    /// The smallest number it can have.
    /// </summary>
    public double? Minimum { get; init; }

    /// <summary>
    /// The largest number it can have.
    /// </summary>
    public double? Maximum { get; init; }

    /// <summary>
    /// Its place on the page.
    /// </summary>
    public int Order { get; init; }
}
