using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.Extensibility.Contributions.Settings;

/// <summary>
/// One value on a settings page.
/// </summary>
public abstract partial class Setting : ObservableObject
{
    private readonly ISettingValue _value;

    /// <summary>
    /// Creates a setting.
    /// </summary>
    /// <param name="value">Where the value is kept.</param>
    protected Setting(ISettingValue value)
    {
        _value = value;
    }

    /// <summary>
    /// What the setting is called.
    /// </summary>
    public string Name => _value.Name;

    /// <summary>
    /// What the setting does. Empty when the extension doesn't say.
    /// </summary>
    public string Detail => _value.Detail;

    /// <summary>
    /// Whether the user may change it.
    /// </summary>
    public bool CanChange => _value.CanChange;

    /// <summary>
    /// Why the last value was not taken. Empty when it was.
    /// </summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    /// <summary>
    /// The value as text.
    /// </summary>
    public string Text
    {
        get => _value.Text;
        set
        {
            Problem = _value.TrySet(value);
            OnPropertyChanged();
        }
    }
}
