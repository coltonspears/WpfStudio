using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// The names of an extracted UserControl: the one suggested for an element, the check of a typed one against a folder, and the
/// namespace a folder gives. The form checks with the same rule the worker applies, so a name passes or fails the same in both.
/// </summary>
public static partial class XamlExtractNames
{
    [GeneratedRegex("[^A-Za-z0-9_]")]
    private static partial Regex NotIdentifierCharacter();

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NotLetterOrDigit();

    /// <summary>Why <paramref name="name"/> cannot name the new control in <paramref name="folder"/>; null when it can.</summary>
    public static string? Problem(string? name, XamlExtractFolder? folder)
    {
        if (ItemNames.TypeNameProblem(name ?? "") is { } problem) return problem;
        if (folder is null) return "Choose a folder.";
        if (folder.TakenTypes.Contains(name!, StringComparer.OrdinalIgnoreCase)) return $"{folder.Namespace} already has a type named {name}. Choose another name.";
        if (folder.TakenFiles.Contains(name!, StringComparer.OrdinalIgnoreCase)) return $"{folder.Label} already has a file named {name}. Choose another name.";
        return null;
    }

    /// <summary>
    /// The element's x:Name in Pascal case followed by View, or its type followed by View, numbered when the folder already has it:
    /// a list named orderList suggests OrderListView, a nameless StackPanel StackPanelView.
    /// </summary>
    public static string Suggest(string? elementName, string elementType, XamlExtractFolder? folder)
    {
        var stem = Pascal(elementName) ?? Pascal(elementType) ?? "Extracted";
        if (!stem.EndsWith("View", StringComparison.Ordinal)) stem += "View";
        if (Problem(stem, folder) is null || folder is null) return stem;
        for (int number = 2; number < 1000; number++)
            if (Problem(stem + number, folder) is null) return stem + number;
        return stem;
    }

    /// <summary>A name made of the letters, digits and underscores of <paramref name="value"/>, its first letter upper case; null when nothing is left.</summary>
    private static string? Pascal(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var local = value[(value.LastIndexOf(':') + 1)..];
        var words = NotLetterOrDigit().Split(local).Where(word => word.Length > 0).ToArray();
        var joined = string.Concat(words.Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        if (joined.Length == 0) return null;
        joined = char.ToUpperInvariant(joined[0]) + joined[1..];
        return char.IsAsciiDigit(joined[0]) ? null : joined;
    }

    /// <summary>
    /// The namespace of a new file in <paramref name="folder"/>, by the rule "New WPF item" uses: the root namespace, then each folder
    /// below the project with every character outside A-Z, a-z, 0-9 and _ made an underscore, and an underscore put before a name that
    /// starts with a digit or is a keyword. A folder outside the project gets the root namespace alone.
    /// </summary>
    public static string NamespaceFor(string rootNamespace, string projectDirectory, string folder)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(projectDirectory), Path.GetFullPath(folder));
        if (relative == "." || Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar).Contains("..")) return rootNamespace;
        var parts = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Select(part =>
        {
            var safe = NotIdentifierCharacter().Replace(part, "_");
            return ItemNames.IsIdentifier(safe) ? safe : "_" + safe;
        });
        return string.Join('.', new[] { rootNamespace }.Concat(parts).Where(part => part.Length > 0));
    }

    /// <summary>The root namespace "New WPF item" falls back to when the project declares none: the project's file name with - made _.</summary>
    public static string DefaultRootNamespace(string projectPath) => Path.GetFileNameWithoutExtension(projectPath).Replace('-', '_');
}
