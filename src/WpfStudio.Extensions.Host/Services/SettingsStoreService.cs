using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The settings of extensions, through the older interface.
/// </summary>
/// <param name="store">The settings.</param>
internal sealed class SettingsStoreService(WritableSettingsStore store) : IVsWritableSettingsStore
{
    /// <inheritdoc/>
    public int GetBool(string collectionPath, string propertyName, out int value) =>
        Find(collectionPath, propertyName, out value, () => store.GetBoolean(collectionPath, propertyName) ? 1 : 0);

    /// <inheritdoc/>
    public int GetInt(string collectionPath, string propertyName, out int value) =>
        Find(collectionPath, propertyName, out value, () => store.GetInt32(collectionPath, propertyName));

    /// <inheritdoc/>
    public int GetUnsignedInt(string collectionPath, string propertyName, out uint value) =>
        Find(collectionPath, propertyName, out value, () => store.GetUInt32(collectionPath, propertyName));

    /// <inheritdoc/>
    public int GetString(string collectionPath, string propertyName, out string? value) =>
        Find(collectionPath, propertyName, out value, () => store.GetString(collectionPath, propertyName));

    /// <inheritdoc/>
    public int GetBoolOrDefault(string collectionPath, string propertyName, int defaultValue, out int value)
    {
        value = store.GetBoolean(collectionPath, propertyName, defaultValue != 0) ? 1 : 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetIntOrDefault(string collectionPath, string propertyName, int defaultValue, out int value)
    {
        value = store.GetInt32(collectionPath, propertyName, defaultValue);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetStringOrDefault(string collectionPath, string propertyName, string defaultValue, out string value)
    {
        value = store.GetString(collectionPath, propertyName, defaultValue);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int CollectionExists(string collectionPath, out int pfExists)
    {
        pfExists = store.CollectionExists(collectionPath) ? 1 : 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int PropertyExists(string collectionPath, string propertyName, out int pfExists)
    {
        pfExists = store.PropertyExists(collectionPath, propertyName) ? 1 : 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetBool(string collectionPath, string propertyName, int value) =>
        Change(collectionPath, () => store.SetBoolean(collectionPath, propertyName, value != 0));

    /// <inheritdoc/>
    public int SetInt(string collectionPath, string propertyName, int value) =>
        Change(collectionPath, () => store.SetInt32(collectionPath, propertyName, value));

    /// <inheritdoc/>
    public int SetUnsignedInt(string collectionPath, string propertyName, uint value) =>
        Change(collectionPath, () => store.SetUInt32(collectionPath, propertyName, value));

    /// <inheritdoc/>
    public int SetString(string collectionPath, string propertyName, string value) =>
        Change(collectionPath, () => store.SetString(collectionPath, propertyName, value));

    /// <inheritdoc/>
    public int DeleteProperty(string collectionPath, string propertyName) =>
        store.DeleteProperty(collectionPath, propertyName) ? VSConstants.S_OK : VSConstants.S_FALSE;

    /// <inheritdoc/>
    public int CreateCollection(string collectionPath)
    {
        store.CreateCollection(collectionPath);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int DeleteCollection(string collectionPath) => store.DeleteCollection(collectionPath) ? VSConstants.S_OK : VSConstants.S_FALSE;

    private int Find<T>(string collection, string property, out T? value, Func<T> read)
    {
        var exists = store.PropertyExists(collection, property);
        value = exists ? read() : default;

        return exists ? VSConstants.S_OK : VSConstants.E_INVALIDARG;
    }

    private int Change(string collection, Action change)
    {
        if (!store.CollectionExists(collection))
        {
            return VSConstants.E_INVALIDARG;
        }

        change();

        return VSConstants.S_OK;
    }
}
