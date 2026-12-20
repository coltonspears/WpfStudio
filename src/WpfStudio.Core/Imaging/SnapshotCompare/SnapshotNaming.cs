using System.Security.Cryptography;
using System.Text;

namespace WpfStudio.Core.Imaging.SnapshotCompare;

/// <summary>
/// Where a snapshot's picture goes: <c>&lt;view path without .xaml&gt;/&lt;scenario&gt;.png</c> under the snapshot folder, with
/// forward slashes, so that the index reads the same on every machine. Names are made safe the same way on every
/// system, not by what the running one happens to allow, because the folder may be committed and checked out elsewhere.
/// </summary>
public static class SnapshotNaming
{
    private const int MaximumStem = 80;

    private static readonly string[] DeviceNames = ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];

    /// <summary>
    /// The view's path relative to its project folder with forward slashes, such as <c>Views/OrdersView.xaml</c>. A view
    /// linked from outside the project folder is known by its file name alone.
    /// </summary>
    public static string RelativeView(string projectDirectory, string viewPath)
    {
        string relative = Path.GetRelativePath(Path.GetFullPath(projectDirectory), Path.GetFullPath(viewPath)).Replace('\\', '/');
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../", StringComparison.Ordinal)) relative = Path.GetFileName(viewPath);
        return relative;
    }

    /// <summary>The folder for a view's pictures: its relative path without the extension, each part made safe.</summary>
    public static string ViewFolder(string relativeView)
    {
        string path = relativeView.Replace('\\', '/');
        if (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) path = path[..^5];
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(part => part is not ("." or "..")).Select(part => Safe(part, out _));
        string folder = string.Join('/', parts);
        return folder.Length == 0 ? "_" : folder;
    }

    /// <summary>
    /// A file name for a scenario: its name where that is a safe file name, otherwise a safe form of it followed by a
    /// short hash of the real name, so that two scenarios whose names differ only in unsafe characters do not share a file.
    /// </summary>
    public static string ScenarioStem(string scenario)
    {
        string safe = Safe(scenario, out bool changed);
        return changed ? safe + "-" + Hash(scenario) : safe;
    }

    /// <summary>
    /// The picture's path for a new entry, relative to the snapshot folder. When another entry already uses that file
    /// name in any letter case (two scenarios "Empty" and "empty" are one file on Windows), the scenario's hash is added.
    /// </summary>
    public static string FileFor(string relativeView, string scenario, IEnumerable<SnapshotEntry> existing)
    {
        string folder = ViewFolder(relativeView);
        string file = folder + "/" + ScenarioStem(scenario) + ".png";
        bool taken = existing.Any(entry => string.Equals(entry.File, file, StringComparison.OrdinalIgnoreCase)
            && !(string.Equals(entry.View, relativeView, StringComparison.OrdinalIgnoreCase) && entry.Settings.Scenario == scenario));
        return taken ? folder + "/" + Safe(scenario, out _) + "-" + Hash(scenario) + ".png" : file;
    }

    /// <summary>One path part, safe on Windows, macOS and Linux alike.</summary>
    internal static string Safe(string name, out bool changed)
    {
        var builder = new StringBuilder(name.Length);
        foreach (char character in name)
            builder.Append(character < 32 || character is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' ? '_' : character);
        string safe = builder.ToString().TrimEnd('.', ' ').TrimStart(' ');
        if (safe.Length > MaximumStem) safe = safe[..MaximumStem].TrimEnd('.', ' ');
        if (safe.Length == 0) safe = "_";
        string device = safe.Split('.')[0];
        if (DeviceNames.Contains(device, StringComparer.OrdinalIgnoreCase)) safe = "_" + safe;
        changed = !string.Equals(safe, name, StringComparison.Ordinal);
        return safe;
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..8];
}
