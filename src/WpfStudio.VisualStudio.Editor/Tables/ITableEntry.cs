namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// A row of a table.
    /// </summary>
    public interface ITableEntry
    {
        object Identity { get; }

        bool TryGetValue(string keyName, out object content);

        bool CanSetValue(string keyName);

        bool TrySetValue(string keyName, object content);
    }
}
