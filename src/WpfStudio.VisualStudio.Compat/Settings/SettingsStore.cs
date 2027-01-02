using System.IO;

namespace Microsoft.VisualStudio.Settings;

/// <summary>
/// Settings in named collections.
/// </summary>
public abstract class SettingsStore
{
    public abstract bool GetBoolean(string collectionPath, string propertyName);

    public abstract bool GetBoolean(string collectionPath, string propertyName, bool defaultValue);

    public abstract int GetInt32(string collectionPath, string propertyName);

    public abstract int GetInt32(string collectionPath, string propertyName, int defaultValue);

    public abstract uint GetUInt32(string collectionPath, string propertyName);

    public abstract uint GetUInt32(string collectionPath, string propertyName, uint defaultValue);

    public abstract long GetInt64(string collectionPath, string propertyName);

    public abstract long GetInt64(string collectionPath, string propertyName, long defaultValue);

    public abstract ulong GetUInt64(string collectionPath, string propertyName);

    public abstract ulong GetUInt64(string collectionPath, string propertyName, ulong defaultValue);

    public abstract string GetString(string collectionPath, string propertyName);

    public abstract string GetString(string collectionPath, string propertyName, string defaultValue);

    public abstract MemoryStream GetMemoryStream(string collectionPath, string propertyName);

    public abstract bool PropertyExists(string collectionPath, string propertyName);

    public abstract bool CollectionExists(string collectionPath);

    public abstract DateTime GetLastWriteTime(string collectionPath);

    public abstract int GetSubCollectionCount(string collectionPath);

    public abstract int GetPropertyCount(string collectionPath);

    public abstract IEnumerable<string> GetSubCollectionNames(string collectionPath);

    public abstract IEnumerable<string> GetPropertyNames(string collectionPath);
}
