using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// Changes settings for an extension.
/// </summary>
/// <param name="store">The values.</param>
/// <param name="table">The descriptions.</param>
/// <param name="source">Who changes them.</param>
internal sealed class UnifiedWriter(IUnifiedStore store, ISettingsTable table, Guid source) : UnifiedReader(store, table), ISettingsWriter
{
    private readonly Dictionary<string, string> _waiting = [];

    /// <inheritdoc/>
    public SettingChangeResult EnqueueChange<T>(string moniker, T value) => EnqueueChange(moniker, value, SettingWriteOptions.None);

    /// <inheritdoc/>
    public SettingChangeResult EnqueueChange<T>(string moniker, T value, SettingWriteOptions options) => options.HasFlag(SettingWriteOptions.ApplyMigration)
        ? new SettingChangeResult(SettingChangeOutcome.NoMigration, false, "WpfStudio doesn't know older forms of settings.")
        : Queue(moniker, value);

    /// <inheritdoc/>
    public SettingChangeResult EnqueueArrayChange<T>(string moniker, IReadOnlyList<T> value) => Queue(moniker, value);

    /// <inheritdoc/>
    public SettingCommitResult RequestCommit(string changeDescription)
    {
        if (_waiting.Count == 0)
        {
            return new SettingCommitResult(SettingCommitOutcome.NoChangesQueued, null);
        }

        Store.Save(new Dictionary<string, string>(_waiting), source);
        _waiting.Clear();

        return new SettingCommitResult(SettingCommitOutcome.Success, null);
    }

    /// <inheritdoc/>
    public SettingCommitResult Commit(string changeDescription) => RequestCommit(changeDescription);

    private SettingChangeResult Queue<T>(string moniker, T value)
    {
        ArgumentException.ThrowIfNullOrEmpty(moniker);
        ArgumentNullException.ThrowIfNull(value);
        var json = SettingValues.Write(value);
        var setting = Table.Find(moniker);
        if (setting is not null && SettingValues.ProblemOf(setting, json) is { Length: > 0 } problem)
        {
            return new SettingChangeResult(SettingChangeOutcome.InvalidValue, false, problem);
        }

        _waiting[moniker] = json;

        return new SettingChangeResult(
            setting is null ? SettingChangeOutcome.PendingCommitWithoutValidation : SettingChangeOutcome.PendingCommit,
            json != (Store.Find(moniker) ?? setting?.Default),
            null);
    }
}
