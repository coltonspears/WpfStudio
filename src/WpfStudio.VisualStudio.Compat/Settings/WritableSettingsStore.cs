using System.IO;

namespace Microsoft.VisualStudio.Settings;

/// <summary>
/// Settings in named collections that can be changed.
/// </summary>
public abstract class WritableSettingsStore : SettingsStore
{
    public abstract void SetBoolean(string collectionPath, string propertyName, bool value);

    public abstract void SetInt32(string collectionPath, string propertyName, int value);

    public abstract void SetUInt32(string collectionPath, string propertyName, uint value);

    public abstract void SetInt64(string collectionPath, string propertyName, long value);

    public abstract void SetUInt64(string collectionPath, string propertyName, ulong value);

    public abstract void SetString(string collectionPath, string propertyName, string value);

    public abstract void SetMemoryStream(string collectionPath, string propertyName, MemoryStream value);

    public abstract void CreateCollection(string collectionPath);

    public abstract bool DeleteCollection(string collectionPath);

    public abstract bool DeleteProperty(string collectionPath, string propertyName);
}
