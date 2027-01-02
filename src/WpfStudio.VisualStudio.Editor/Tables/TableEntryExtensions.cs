using System;

namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// Reads values of a row as the type that they have.
    /// </summary>
    public static class TableEntryExtensions
    {
        public static bool TryGetValue<T>(this ITableEntry entry, string keyName, out T content) => entry.TryGetValue(keyName, out content, default(T));

        public static bool TryGetValue<T>(this ITableEntry entry, string keyName, out T content, T defaultValue) => entry.TryGetValue(keyName, out content, () => defaultValue);

        public static bool TryGetValue<T>(this ITableEntry entry, string keyName, out T content, Func<T> defaultValue)
        {
            if (entry.TryGetValue(keyName, out object value) && value is T typed)
            {
                content = typed;

                return true;
            }

            content = defaultValue is null ? default : defaultValue();

            return false;
        }
    }
}
