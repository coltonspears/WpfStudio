using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// Reads settings for an extension.
/// </summary>
/// <param name="store">The values.</param>
/// <param name="table">The descriptions.</param>
internal class UnifiedReader(IUnifiedStore store, ISettingsTable table) : ISettingsReader
{
    /// <summary>
    /// The values.
    /// </summary>
    protected IUnifiedStore Store => store;

    /// <summary>
    /// The descriptions.
    /// </summary>
    protected ISettingsTable Table => table;

    /// <inheritdoc/>
    public SettingRetrieval<T> GetValue<T>(string moniker, SettingReadOptions readOptions = SettingReadOptions.RequireValidation) => Read<T>(moniker, typeof(T), readOptions);

    /// <inheritdoc/>
    public SettingRetrieval<object> GetValue(string moniker, Type targetType, SettingReadOptions readOptions = SettingReadOptions.RequireValidation) =>
        Read<object>(moniker, targetType, readOptions);

    /// <inheritdoc/>
    public T GetValueOrThrow<T>(string moniker) => ReadOrThrow<T>(moniker, typeof(T));

    /// <inheritdoc/>
    public object GetValueOrThrow(string moniker, Type targetType) => ReadOrThrow<object>(moniker, targetType);

    /// <inheritdoc/>
    public SettingRetrieval<IReadOnlyList<T>> GetArray<T>(string moniker, SettingReadOptions readOptions = SettingReadOptions.RequireValidation) =>
        Read<IReadOnlyList<T>>(moniker, typeof(IReadOnlyList<T>), readOptions);

    /// <inheritdoc/>
    public IReadOnlyList<T> GetArrayOrThrow<T>(string moniker) => ReadOrThrow<IReadOnlyList<T>>(moniker, typeof(IReadOnlyList<T>));

    /// <inheritdoc/>
    public IDisposable SubscribeToChanges(Action<SettingsUpdate> handler, params string[] monikerPatterns)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(monikerPatterns);
        ArgumentOutOfRangeException.ThrowIfZero(monikerPatterns.Length);

        return store.Listen(handler, monikerPatterns);
    }

    private static SettingRetrieval<T> Failed<T>(SettingRetrievalOutcome outcome, string message) => new(outcome, message, default);

    private SettingRetrieval<T> Read<T>(string moniker, Type type, SettingReadOptions options)
    {
        ArgumentException.ThrowIfNullOrEmpty(moniker);
        var setting = table.Find(moniker);
        if (setting is null && options.HasFlag(SettingReadOptions.RequireRegistration))
        {
            return Failed<T>(SettingRetrievalOutcome.NotRegistered, $"No extension has described the setting {moniker}.");
        }

        if (store.Find(moniker) is { } saved)
        {
            return setting is not null && options.HasFlag(SettingReadOptions.RequireValidation) && SettingValues.ProblemOf(setting, saved) is { Length: > 0 } problem
                ? Failed<T>(SettingRetrievalOutcome.FailedValidation, problem)
                : Convert<T>(moniker, type, saved);
        }

        return setting is null || options.HasFlag(SettingReadOptions.NoFallbackToDefault)
            ? Failed<T>(SettingRetrievalOutcome.NotPersisted, $"The setting {moniker} has no value of its own.")
            : Convert<T>(moniker, type, setting.Default);
    }

    private static SettingRetrieval<T> Convert<T>(string moniker, Type type, string json) => SettingValues.TryRead(json, type, out var value) && value is T found
        ? new SettingRetrieval<T>(SettingRetrievalOutcome.Success, null, found)
        : Failed<T>(SettingRetrievalOutcome.InvalidType, $"The setting {moniker} can't be read as {type.Name}.");

    private T ReadOrThrow<T>(string moniker, Type type)
    {
        ArgumentException.ThrowIfNullOrEmpty(moniker);
        var setting = table.Find(moniker) ?? throw new SettingNotRegisteredException($"No extension has described the setting {moniker}.");
        if (Read<T>(moniker, type, SettingReadOptions.RequireValidation) is { Outcome: SettingRetrievalOutcome.Success, Value: { } read })
        {
            return read;
        }

        return SettingValues.TryRead(setting.Default, type, out var value) && value is T usual
            ? usual
            : throw new IncompatibleSettingTypeException($"The setting {moniker} can't be read as {type.Name}.");
    }
}
