using System.Text.RegularExpressions;

namespace WpfStudio.Core.Projects;

/// <summary>
/// The rules a name typed in Solution Explorer must meet: a C# type name, a file or folder name Windows accepts, a project
/// name. Each check answers with the reason to show beside the box, or null when the name will do.
/// </summary>
public static partial class ItemNames
{
    [GeneratedRegex(@"^[\p{L}_][\p{L}\p{Nd}_]*$")]
    private static partial Regex Identifier();

    private static readonly HashSet<string> Keywords = new("abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while".Split(' '), StringComparer.Ordinal);
    // Windows keeps these for devices, with any extension: CON.txt cannot be created either.
    private static readonly HashSet<string> DeviceNames = new(["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"], StringComparer.OrdinalIgnoreCase);
    // The same on every system, so a name refused on Windows is refused in a test on Linux too.
    private const string ForbiddenCharacters = "<>:\"/\\|?*";
    /// <summary>Build output and tool folders. Nothing is created in them, moved into them or deleted from them through Solution Explorer.</summary>
    private static readonly HashSet<string> ProtectedFolders = new(["bin", "obj", ".git", ".vs"], StringComparer.OrdinalIgnoreCase);

    public static bool IsIdentifier(string name) => Identifier().IsMatch(name) && !Keywords.Contains(name);
    public static bool IsProtectedFolder(string name) => ProtectedFolders.Contains(name);

    /// <summary>Why <paramref name="name"/> cannot name a class, interface, record, enum or struct; null when it can.</summary>
    public static string? TypeNameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Enter a name.";
        if (name != name.Trim()) return "Remove the spaces around the name.";
        if (name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) return "Enter the type's name without .cs.";
        if (Keywords.Contains(name)) return $"'{name}' is a C# keyword. Choose another name.";
        if (char.IsDigit(name[0])) return "A type name cannot start with a digit.";
        if (!Identifier().IsMatch(name)) return "Use letters, digits and underscores only.";
        return null;
    }

    /// <summary>Why Windows would refuse <paramref name="name"/> as a file name; null when it is fine.</summary>
    public static string? FileNameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Enter a name.";
        if (name is "." or "..") return "Enter a name, not a path.";
        if (name.IndexOfAny(['/', '\\']) >= 0) return "Enter a name without a folder. Choose the folder in Solution Explorer first.";
        foreach (var character in name)
        {
            if (character < ' ') return "The name contains a control character.";
            if (ForbiddenCharacters.Contains(character)) return $"A name cannot contain {character}";
        }
        if (name[0] == ' ') return "A name cannot start with a space.";
        if (name[^1] is ' ' or '.') return "A name cannot end with a space or a dot.";
        var stem = name.Split('.')[0].TrimEnd(' ');
        if (DeviceNames.Contains(stem)) return $"Windows reserves the name {stem.ToUpperInvariant()}.";
        if (name.Length > 255) return "The name is longer than 255 characters.";
        return null;
    }

    /// <summary>A folder name must be a valid file name and must not be one of the folders builds and tools own.</summary>
    public static string? FolderNameProblem(string name) =>
        FileNameProblem(name) ?? (IsProtectedFolder(name) ? $"'{name}' is kept for build output and tools. Choose another name." : null);

    /// <summary>A project's name becomes its folder, its file and its default namespace, so it must suit all three.</summary>
    public static string? ProjectNameProblem(string name)
    {
        if (FolderNameProblem(name) is { } problem) return problem;
        if (name.Contains(' ')) return "Use a name without spaces: it becomes the project's namespace.";
        if (name.Split('.').Any(part => part.Length == 0 || !Identifier().IsMatch(part))) return "Use letters, digits, underscores and single dots only, with no part starting with a digit.";
        if (name.Split('.').FirstOrDefault(Keywords.Contains) is { } keyword) return $"'{keyword}' is a C# keyword. Choose another name.";
        return null;
    }

    /// <summary>The name with every character an identifier cannot hold replaced, as MSBuild does for a default namespace.</summary>
    public static string SafeIdentifier(string value)
    {
        var safe = Regex.Replace(value, @"[^\p{L}\p{Nd}_]", "_");
        if (safe.Length == 0 || char.IsDigit(safe[0]) || Keywords.Contains(safe)) safe = "_" + safe;
        return safe;
    }

    /// <summary>What MSBuild uses when the project declares no RootNamespace: the project's name with what a namespace cannot hold replaced.</summary>
    public static string DefaultRootNamespace(string projectPath) =>
        string.Join('.', Path.GetFileNameWithoutExtension(projectPath).Split('.', StringSplitOptions.RemoveEmptyEntries).Select(SafeIdentifier));

    /// <summary>
    /// The namespace Visual Studio gives a new file: the project's root namespace followed by the folders between the
    /// project and the file. A folder outside the project gets the root namespace alone.
    /// </summary>
    public static string NamespaceForFolder(string rootNamespace, string projectDirectory, string directory)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(projectDirectory), Path.GetFullPath(directory));
        if (relative == "." || Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar).Contains("..")) return rootNamespace;
        var folders = string.Join('.', relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Select(SafeIdentifier));
        return rootNamespace.Length == 0 ? folders : rootNamespace + "." + folders;
    }

    [GeneratedRegex(@"\b(?:class|interface|struct|enum|record)\s+(?:(?:class|struct)\s+)?(?<name>[\p{L}_][\p{L}\p{Nd}_]*)")]
    private static partial Regex TypeDeclaration();

    /// <summary>
    /// Where <paramref name="typeName"/> is declared in C# text: the offset of the name itself, which is where a rename is
    /// asked for. -1 when the text declares no such type. Declarations in comments are passed over.
    /// </summary>
    public static int FindTypeDeclaration(string text, string typeName)
    {
        foreach (Match match in TypeDeclaration().Matches(text))
        {
            var name = match.Groups["name"];
            if (name.Value != typeName) continue;
            var lineStart = text.LastIndexOf('\n', match.Index) + 1;
            var before = text.AsSpan(lineStart, match.Index - lineStart);
            if (before.Contains("//", StringComparison.Ordinal) || before.TrimStart().StartsWith("*") || before.Contains("\"", StringComparison.Ordinal)) continue;
            return name.Index;
        }
        return -1;
    }

    [GeneratedRegex(@"^(?<lead>[ \t]*namespace[ \t]+)(?<name>[\p{L}_][\p{L}\p{Nd}_.]*)", RegexOptions.Multiline)]
    private static partial Regex NamespaceDeclaration();

    /// <summary>The namespace a C# file declares, when it declares exactly one; otherwise null.</summary>
    public static string? DeclaredNamespace(string text) =>
        NamespaceDeclaration().Matches(text) is [var only] ? only.Groups["name"].Value : null;

    /// <summary>
    /// The text with its one namespace declaration renamed, for a file that moved to another folder. Null when the file
    /// declares no namespace or more than one, or already declares <paramref name="newNamespace"/>: then nothing is offered.
    /// </summary>
    public static string? WithNamespace(string text, string newNamespace)
    {
        if (NamespaceDeclaration().Matches(text) is not [var only] || only.Groups["name"].Value == newNamespace) return null;
        var name = only.Groups["name"];
        return string.Concat(text.AsSpan(0, name.Index), newNamespace, text.AsSpan(name.Index + name.Length));
    }
}
