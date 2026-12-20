using System.Text;

namespace WpfStudio.Core.Layout;

/// <summary>The names of window layouts: the three that always exist, what a name may be, and a free name to suggest.</summary>
public static class WindowLayoutNames
{
    /// <summary>The arrangement the window starts with, as Reset gives it. It is not stored and cannot be replaced.</summary>
    public const string Default = "Default";
    /// <summary>Applied while a program is being debugged unless the rule says otherwise.</summary>
    public const string Debugging = "Debugging";
    /// <summary>The editor alone: every tool pane hidden.</summary>
    public const string Focus = "Focus";
    public const int MaxLength = 60;
    public static IReadOnlyList<string> BuiltIn { get; } = [Default, Debugging, Focus];

    /// <summary>Layout names are compared without regard to case, as file names are on Windows.</summary>
    public static bool Same(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    public static bool IsBuiltIn(string? name) => BuiltIn.Any(builtIn => Same(builtIn, name));

    /// <summary>The name as it is kept: trimmed, with each run of white space made one space.</summary>
    public static string Clean(string? name)
    {
        var builder = new StringBuilder();
        foreach (var part in (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (builder.Length > 0) builder.Append(' ');
            builder.Append(part);
        }
        return builder.ToString();
    }

    /// <summary>What is wrong with a cleaned name, said so that the person knows what to do; null when it can be used.</summary>
    public static string? Problem(string name)
    {
        if (name.Length == 0) return "Type a name for the layout.";
        if (name.Length > MaxLength) return $"Use a name of at most {MaxLength} characters.";
        if (name.Any(char.IsControl)) return "Use letters, digits, spaces and punctuation only.";
        return null;
    }

    /// <summary>"My layout", or the first of "My layout 2", "My layout 3"… that no layout has.</summary>
    public static string FreeName(IEnumerable<string> taken, string stem = "My layout")
    {
        var names = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(stem)) return stem;
        for (var number = 2; ; number++)
            if (!names.Contains($"{stem} {number}")) return $"{stem} {number}";
    }
}
