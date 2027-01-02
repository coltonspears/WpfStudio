namespace Microsoft.VisualStudio.Utilities.UnifiedSettings;

/// <summary>
/// Changes settings. Nothing is saved before <see cref="RequestCommit"/>.
/// </summary>
public interface ISettingsWriter : ISettingsReader
{
    SettingChangeResult EnqueueChange<T>(string moniker, T value);

    SettingChangeResult EnqueueChange<T>(string moniker, T value, SettingWriteOptions options);

    SettingChangeResult EnqueueArrayChange<T>(string moniker, IReadOnlyList<T> value);

    SettingCommitResult RequestCommit(string changeDescription);

    [Obsolete("This method will be removed. Use RequestCommit instead.")]
    SettingCommitResult Commit(string changeDescription);
}
