using System.Runtime.InteropServices;
using System.Text;

namespace WpfStudio.Core.Tests.Agents;

/// <summary>
/// Writes a database for a test with the library that is part of Windows.
/// </summary>
internal static class SqliteFile
{
    private const string Library = "winsqlite3.dll";

    public static void Create(string path, string sql)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? "");
        Assert.Equal(0, sqlite3_open(Encoding.UTF8.GetBytes(path + '\0'), out var database));
        try
        {
            Assert.Equal(0, sqlite3_exec(database, Encoding.UTF8.GetBytes(sql + '\0'), 0, 0, 0));
        }
        finally
        {
            Assert.Equal(0, sqlite3_close(database));
        }
    }

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_open(byte[] path, out nint database);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_exec(nint database, byte[] sql, nint callback, nint argument, nint error);

    [DllImport(Library)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int sqlite3_close(nint database);
}
