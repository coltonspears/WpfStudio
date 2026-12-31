using System.Runtime.InteropServices;
using System.Text;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Reads a SQLite database with the library that is part of Windows. Two agents keep their list of conversations in one,
/// and reading a handful of columns doesn't justify shipping a database engine.
/// </summary>
internal static class WindowsSqlite
{
    private const string Library = "winsqlite3.dll";
    private const int Ok = 0;
    private const int Row = 100;
    private const int Done = 101;
    private const int OpenReadOnly = 1;

    // The agent may be writing; its transactions are short.
    private const int BusyMilliseconds = 1000;

    // Tells SQLite to copy the argument before the call returns.
    private static readonly nint Transient = -1;

    /// <summary>
    /// Runs a query whose arguments replace its question marks. Throws <see cref="IOException"/> when the database can't be
    /// read or doesn't have the tables and columns the query names.
    /// </summary>
    public static IReadOnlyList<T> Query<T>(string path, string sql, Func<SqliteRow, T> read, params string[] arguments)
    {
        try
        {
            return Run(path, sql, read, arguments);
        }
        catch (DllNotFoundException error)
        {
            throw new IOException("This version of Windows has no SQLite library.", error);
        }
    }

    private static List<T> Run<T>(string path, string sql, Func<SqliteRow, T> read, string[] arguments)
    {
        var database = nint.Zero;
        var statement = nint.Zero;
        try
        {
            Check(sqlite3_open_v2(Utf8(path), out database, OpenReadOnly, nint.Zero), database);
            Check(sqlite3_busy_timeout(database, BusyMilliseconds), database);
            Check(sqlite3_prepare_v2(database, Utf8(sql), -1, out statement, nint.Zero), database);
            for (var index = 0; index < arguments.Length; index++)
            {
                Check(sqlite3_bind_text(statement, index + 1, Utf8(arguments[index]), -1, Transient), database);
            }

            var rows = new List<T>();
            var result = sqlite3_step(statement);
            while (result == Row)
            {
                rows.Add(read(new SqliteRow(statement)));
                result = sqlite3_step(statement);
            }

            Check(result == Done ? Ok : result, database);

            return rows;
        }
        finally
        {
            _ = sqlite3_finalize(statement);
            _ = sqlite3_close_v2(database);
        }
    }

    private static void Check(int result, nint database)
    {
        if (result != Ok)
        {
            throw new IOException(Marshal.PtrToStringUTF8(sqlite3_errmsg(database)) ?? "SQLite error " + result);
        }
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + '\0');

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_open_v2(byte[] path, out nint database, int flags, nint fileSystem);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_busy_timeout(nint database, int milliseconds);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_prepare_v2(nint database, byte[] sql, int length, out nint statement, nint tail);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_bind_text(nint statement, int index, byte[] text, int length, nint destructor);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_step(nint statement);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint sqlite3_column_text(nint statement, int column);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern long sqlite3_column_int64(nint statement, int column);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint sqlite3_errmsg(nint database);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_finalize(nint statement);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_close_v2(nint database);

    /// <summary>
    /// The row a query stands on, valid only while it is being read.
    /// </summary>
    internal readonly struct SqliteRow(nint statement)
    {
        /// <summary>
        /// The text of a column; null for an empty one.
        /// </summary>
        public string? Text(int column) => Marshal.PtrToStringUTF8(sqlite3_column_text(statement, column)) is { Length: > 0 } text ? text : null;

        /// <summary>
        /// The number in a column; 0 when there is none.
        /// </summary>
        public long Number(int column) => sqlite3_column_int64(statement, column);
    }
}
