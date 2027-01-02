namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// A row that has no values by itself.
    /// </summary>
    public abstract class TableEntryBase : ITableEntry
    {
        public virtual object Identity => this;

        public virtual bool TryGetValue(string keyName, out object content)
        {
            content = null;

            return false;
        }

        public virtual bool CanSetValue(string keyName) => false;

        public virtual bool TrySetValue(string keyName, object content) => false;
    }
}
