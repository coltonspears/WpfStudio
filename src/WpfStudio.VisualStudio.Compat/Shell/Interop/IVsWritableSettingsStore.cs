namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Settings in named collections that can be changed.
/// </summary>
public interface IVsWritableSettingsStore : IVsSettingsStore
{
    new int GetBool(string collectionPath, string propertyName, out int value);

    new int GetInt(string collectionPath, string propertyName, out int value);

    new int GetUnsignedInt(string collectionPath, string propertyName, out uint value);

    new int GetString(string collectionPath, string propertyName, out string value);

    new int GetBoolOrDefault(string collectionPath, string propertyName, int defaultValue, out int value);

    new int GetIntOrDefault(string collectionPath, string propertyName, int defaultValue, out int value);

    new int GetStringOrDefault(string collectionPath, string propertyName, string defaultValue, out string value);

    new int CollectionExists(string collectionPath, out int pfExists);

    new int PropertyExists(string collectionPath, string propertyName, out int pfExists);

    int SetBool(string collectionPath, string propertyName, int value);

    int SetInt(string collectionPath, string propertyName, int value);

    int SetUnsignedInt(string collectionPath, string propertyName, uint value);

    int SetString(string collectionPath, string propertyName, string value);

    int DeleteProperty(string collectionPath, string propertyName);

    int CreateCollection(string collectionPath);

    int DeleteCollection(string collectionPath);
}
