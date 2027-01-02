namespace WpfStudio.Extensibility.Contributions.Settings;

/// <summary>
/// A setting that is on or off.
/// </summary>
/// <param name="value">Where the value is kept.</param>
public sealed class SwitchSetting(ISettingValue value) : Setting(value)
{
    /// <summary>
    /// Whether it is on.
    /// </summary>
    public bool IsOn
    {
        get => bool.TryParse(Text, out var isOn) && isOn;
        set
        {
            Text = value ? bool.TrueString : bool.FalseString;
            OnPropertyChanged();
        }
    }
}
