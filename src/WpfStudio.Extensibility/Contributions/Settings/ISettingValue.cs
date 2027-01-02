namespace WpfStudio.Extensibility.Contributions.Settings;

/// <summary>
/// The place a setting is kept in.
/// </summary>
public interface ISettingValue
{
    /// <summary>
    /// What the setting is called.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// What the setting does.
    /// </summary>
    string Detail { get; }

    /// <summary>
    /// Whether it may be changed.
    /// </summary>
    bool CanChange { get; }

    /// <summary>
    /// The value as text.
    /// </summary>
    string Text { get; }

    /// <summary>
    /// Changes the value.
    /// </summary>
    /// <param name="text">The new value.</param>
    /// <returns>Why it can't be used, or an empty text.</returns>
    string TrySet(string text);
}
