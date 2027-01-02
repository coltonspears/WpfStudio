using System.Globalization;
using System.IO;
using Microsoft.VisualStudio.Settings;

namespace WpfStudio.Extensions.Host.Settings;

/// <summary>
/// The store in which extensions keep their settings.
/// </summary>
/// <param name="file">The file behind it.</param>
public sealed class FileSettingsStore(SettingsFile file) : WritableSettingsStore
{
    /// <inheritdoc/>
    public override bool GetBoolean(string collectionPath, string propertyName) => bool.Parse(Required(collectionPath, propertyName));

    /// <inheritdoc/>
    public override bool GetBoolean(string collectionPath, string propertyName, bool defaultValue) =>
        bool.TryParse(Find(collectionPath, propertyName), out var value) ? value : defaultValue;

    /// <inheritdoc/>
    public override int GetInt32(string collectionPath, string propertyName) => int.Parse(Required(collectionPath, propertyName), CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public override int GetInt32(string collectionPath, string propertyName, int defaultValue) =>
        int.TryParse(Find(collectionPath, propertyName), CultureInfo.InvariantCulture, out var value) ? value : defaultValue;

    /// <inheritdoc/>
    public override uint GetUInt32(string collectionPath, string propertyName) => uint.Parse(Required(collectionPath, propertyName), CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public override uint GetUInt32(string collectionPath, string propertyName, uint defaultValue) =>
        uint.TryParse(Find(collectionPath, propertyName), CultureInfo.InvariantCulture, out var value) ? value : defaultValue;

    /// <inheritdoc/>
    public override long GetInt64(string collectionPath, string propertyName) => long.Parse(Required(collectionPath, propertyName), CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public override long GetInt64(string collectionPath, string propertyName, long defaultValue) =>
        long.TryParse(Find(collectionPath, propertyName), CultureInfo.InvariantCulture, out var value) ? value : defaultValue;

    /// <inheritdoc/>
    public override ulong GetUInt64(string collectionPath, string propertyName) => ulong.Parse(Required(collectionPath, propertyName), CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public override ulong GetUInt64(string collectionPath, string propertyName, ulong defaultValue) =>
        ulong.TryParse(Find(collectionPath, propertyName), CultureInfo.InvariantCulture, out var value) ? value : defaultValue;

    /// <inheritdoc/>
    public override string GetString(string collectionPath, string propertyName) => Required(collectionPath, propertyName);

    /// <inheritdoc/>
    public override string GetString(string collectionPath, string propertyName, string defaultValue) => Find(collectionPath, propertyName) ?? defaultValue;

    /// <inheritdoc/>
    public override MemoryStream GetMemoryStream(string collectionPath, string propertyName) => new(Convert.FromBase64String(Required(collectionPath, propertyName)));

    /// <inheritdoc/>
    public override bool PropertyExists(string collectionPath, string propertyName) => Find(collectionPath, propertyName) is not null;

    /// <inheritdoc/>
    public override bool CollectionExists(string collectionPath) => file.Read(all => all.ContainsKey(PathOf(collectionPath)));

    /// <inheritdoc/>
    public override DateTime GetLastWriteTime(string collectionPath) => DateTime.MinValue;

    /// <inheritdoc/>
    public override int GetSubCollectionCount(string collectionPath) => GetSubCollectionNames(collectionPath).Count();

    /// <inheritdoc/>
    public override int GetPropertyCount(string collectionPath) => GetPropertyNames(collectionPath).Count();

    /// <inheritdoc/>
    public override IEnumerable<string> GetSubCollectionNames(string collectionPath)
    {
        var start = PathOf(collectionPath) is { Length: > 0 } path ? path + "\\" : "";

        return file.Read(all => all.Keys
            .Where(name => name.StartsWith(start, StringComparison.OrdinalIgnoreCase) && name.Length > start.Length)
            .Select(name => name[start.Length..].Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    /// <inheritdoc/>
    public override IEnumerable<string> GetPropertyNames(string collectionPath) =>
        file.Read(all => all.TryGetValue(PathOf(collectionPath), out var values) ? values.Keys.ToList() : []);

    /// <inheritdoc/>
    public override void SetBoolean(string collectionPath, string propertyName, bool value) => Set(collectionPath, propertyName, value ? bool.TrueString : bool.FalseString);

    /// <inheritdoc/>
    public override void SetInt32(string collectionPath, string propertyName, int value) => Set(collectionPath, propertyName, value.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc/>
    public override void SetUInt32(string collectionPath, string propertyName, uint value) => Set(collectionPath, propertyName, value.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc/>
    public override void SetInt64(string collectionPath, string propertyName, long value) => Set(collectionPath, propertyName, value.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc/>
    public override void SetUInt64(string collectionPath, string propertyName, ulong value) => Set(collectionPath, propertyName, value.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc/>
    public override void SetString(string collectionPath, string propertyName, string value) => Set(collectionPath, propertyName, value ?? "");

    /// <inheritdoc/>
    public override void SetMemoryStream(string collectionPath, string propertyName, MemoryStream value)
    {
        Set(collectionPath, propertyName, Convert.ToBase64String(value.ToArray()));
    }

    /// <inheritdoc/>
    public override void CreateCollection(string collectionPath) =>
        file.Change(all => all.TryAdd(PathOf(collectionPath), new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase)));

    /// <inheritdoc/>
    public override bool DeleteCollection(string collectionPath)
    {
        var path = PathOf(collectionPath);

        return file.Change(all =>
        {
            var leaving = all.Keys.Where(name => name.Equals(path, StringComparison.OrdinalIgnoreCase) || name.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)).ToList();
            leaving.ForEach(name => all.Remove(name));

            return leaving.Count > 0;
        });
    }

    /// <inheritdoc/>
    public override bool DeleteProperty(string collectionPath, string propertyName) =>
        file.Change(all => all.TryGetValue(PathOf(collectionPath), out var values) && values.Remove(propertyName));

    private static string PathOf(string collection) => (collection ?? "").Trim('\\');

    private string? Find(string collection, string property) =>
        file.Read(all => all.TryGetValue(PathOf(collection), out var values) ? values.GetValueOrDefault(property) : null);

    private string Required(string collection, string property) =>
        Find(collection, property) ?? throw new ArgumentException($"There is no setting {property} in {collection}.", nameof(property));

    private void Set(string collection, string property, string value)
    {
        var path = PathOf(collection);
        file.Change(all =>
        {
            // As in Visual Studio, a collection has to be made before something can be kept in it.
            if (!all.TryGetValue(path, out var values))
            {
                throw new ArgumentException($"There is no collection {collection}.", nameof(collection));
            }

            values[property] = value;

            return true;
        });
    }
}
