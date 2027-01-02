namespace WpfStudio.Extensibility.Contributions.Settings;

/// <summary>
/// A setting with a few possible values.
/// </summary>
/// <param name="value">Where the value is kept.</param>
/// <param name="choices">The possible values.</param>
public sealed class ChoiceSetting(ISettingValue value, IReadOnlyList<string> choices) : Setting(value)
{
    /// <summary>
    /// The possible values.
    /// </summary>
    public IReadOnlyList<string> Choices { get; } = choices;
}
