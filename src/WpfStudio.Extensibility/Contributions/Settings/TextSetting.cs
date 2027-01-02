namespace WpfStudio.Extensibility.Contributions.Settings;

/// <summary>
/// A setting that is typed.
/// </summary>
/// <param name="value">Where the value is kept.</param>
public sealed class TextSetting(ISettingValue value) : Setting(value);
