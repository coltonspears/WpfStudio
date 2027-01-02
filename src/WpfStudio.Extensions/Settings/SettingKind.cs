namespace WpfStudio.Extensions.Settings;

/// <summary>
/// What a setting holds.
/// </summary>
public enum SettingKind
{
    /// <summary>
    /// Something that can't be typed on a page, such as a list.
    /// </summary>
    Other,

    /// <summary>
    /// On or off.
    /// </summary>
    Switch,

    /// <summary>
    /// Text.
    /// </summary>
    Text,

    /// <summary>
    /// A whole number.
    /// </summary>
    Whole,

    /// <summary>
    /// Any number.
    /// </summary>
    Number
}
