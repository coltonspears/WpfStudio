using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Contracts;

namespace WpfStudio.Runtime.Terminal;

/// <summary>What a terminal needs of the program it is in: how to look, the clipboard, and where its links go.</summary>
public interface ITerminalHost
{
    TerminalLook Look { get; }

    /// <summary>Raised on the UI thread.</summary>
    event Action? LookChanged;

    IClipboardService Clipboard { get; }

    /// <summary>Folders a relative path in the output can start from, besides the one the shell was started in.</summary>
    IReadOnlyList<string> LinkFolders { get; }

    /// <summary>Opens a file the output names, at a line and column that count from 1.</summary>
    void OpenFile(string path, int line, int column);

    /// <summary>Opens a web address the output names, in the browser.</summary>
    void OpenPage(string address);

    /// <summary>Says something in the status bar.</summary>
    void Report(string message);
}

/// <summary>The font and colours of a terminal. Colours are written as <c>#RRGGBB</c>.</summary>
public sealed record TerminalLook
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>One family, or several with commas between, as WPF takes them.</summary>
    public string FontFamily { get; init; } = "Cascadia Mono, Consolas";
    public double FontSize { get; init; } = 13;
    public TerminalColours Colours { get; init; } = new();

    /// <summary>What the page takes, in the names of xterm's options.</summary>
    internal string ToJson() => JsonSerializer.Serialize(new
    {
        FontFamily = string.Join(", ", FontFamily.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(family => '"' + family.Replace("\"", "", StringComparison.Ordinal).Replace("\\", "", StringComparison.Ordinal) + '"')
            .Append("monospace")),
        FontSize,
        Theme = Colours
    }, Web);
}

/// <summary>The colours of xterm's theme, under its names. One that is null is xterm's own.</summary>
public sealed record TerminalColours
{
    public string Background { get; init; } = "#18191D";
    public string Foreground { get; init; } = "#E4E5E9";
    public string Cursor { get; init; } = "#8C94FF";
    public string SelectionBackground { get; init; } = "#33386A";
    public string? Black { get; init; }
    public string? Red { get; init; }
    public string? Green { get; init; }
    public string? Yellow { get; init; }
    public string? Blue { get; init; }
    public string? Magenta { get; init; }
    public string? Cyan { get; init; }
    public string? White { get; init; }
    public string? BrightBlack { get; init; }
    public string? BrightRed { get; init; }
    public string? BrightGreen { get; init; }
    public string? BrightYellow { get; init; }
    public string? BrightBlue { get; init; }
    public string? BrightMagenta { get; init; }
    public string? BrightCyan { get; init; }
    public string? BrightWhite { get; init; }
}

/// <summary>Which of the paths a program wrote are files here. What a program writes is not trusted.</summary>
public static class TerminalLinks
{
    /// <summary>The file or folder a path names, looked for from each folder in turn; null when there is none.</summary>
    public static string? Resolve(string path, IEnumerable<string> folders)
    {
        // Only asking whether a file on a server is there would sign in to that server, and a device is no file.
        if (path.Length is 0 or > 1024 || path[0] is '\\' or '/' || path.Contains("//", StringComparison.Ordinal) || path.Contains("\\\\", StringComparison.Ordinal)) return null;
        try
        {
            if (Path.IsPathFullyQualified(path)) return Existing(Path.GetFullPath(path));
            // "C:name" is relative to a folder nobody sees.
            if (path.Contains(':', StringComparison.Ordinal)) return null;
            // Git writes a/src/Order.cs and b/src/Order.cs for the two sides of a difference.
            string[] names = path.StartsWith("a/", StringComparison.Ordinal) || path.StartsWith("b/", StringComparison.Ordinal) ? [path, path[2..]] : [path];
            return folders.SelectMany(_ => names, (folder, name) => Existing(Path.GetFullPath(name, folder))).FirstOrDefault(found => found is not null);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Existing(string path) => Path.Exists(path) ? path : null;
}
