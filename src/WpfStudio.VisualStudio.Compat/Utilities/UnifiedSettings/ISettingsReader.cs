namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// Reads settings by their names, such as <c>environment.general.visualExperience.colorTheme</c>.
/// </summary>
public interface ISettingsReader
{
    SettingRetrieval<T> GetValue<T>(string moniker, SettingReadOptions readOptions = SettingReadOptions.RequireValidation);

    SettingRetrieval<object> GetValue(string moniker, Type targetType, SettingReadOptions readOptions = SettingReadOptions.RequireValidation);

    T GetValueOrThrow<T>(string moniker);

    object GetValueOrThrow(string moniker, Type targetType);

    SettingRetrieval<IReadOnlyList<T>> GetArray<T>(string moniker, SettingReadOptions readOptions = SettingReadOptions.RequireValidation);

    IReadOnlyList<T> GetArrayOrThrow<T>(string moniker);

    IDisposable SubscribeToChanges(Action<SettingsUpdate> handler, params string[] monikerPatterns);
}
