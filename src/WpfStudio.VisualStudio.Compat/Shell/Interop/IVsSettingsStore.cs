namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Settings in named collections.
/// </summary>
public interface IVsSettingsStore
{
    int GetBool(string collectionPath, string propertyName, out int value);

    int GetInt(string collectionPath, string propertyName, out int value);

    int GetUnsignedInt(string collectionPath, string propertyName, out uint value);

    int GetString(string collectionPath, string propertyName, out string value);

    int GetBoolOrDefault(string collectionPath, string propertyName, int defaultValue, out int value);

    int GetIntOrDefault(string collectionPath, string propertyName, int defaultValue, out int value);

    int GetStringOrDefault(string collectionPath, string propertyName, string defaultValue, out string value);

    int CollectionExists(string collectionPath, out int pfExists);

    int PropertyExists(string collectionPath, string propertyName, out int pfExists);
}
