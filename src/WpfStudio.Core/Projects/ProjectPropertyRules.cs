using System.Text.RegularExpressions;

namespace WpfStudio.Core.Projects;

/// <summary>
/// What a project property may hold. Each check returns null for a value that is fine and otherwise a sentence that says what
/// is wrong and what would be right. An empty value always passes: it means the property is not set. A value that uses an
/// MSBuild property such as <c>$(Version)</c> passes too, since only evaluation knows what it becomes.
/// </summary>
public static partial class ProjectPropertyRules
{
    private static bool Skip(string value) => value.Length == 0 || value.Contains("$(", StringComparison.Ordinal);

    public static string? Version(string value)
    {
        if (Skip(value)) return null;
        if (!PackageVersionPattern().IsMatch(value)) return "Use a version such as 1.0.0 or 1.2.0-beta.1.";
        return value.Split('-', '+')[0].Split('.').All(part => int.TryParse(part, out _)) ? null : "Each part of the version must be a number below 2147483648.";
    }

    public static string? AssemblyVersion(string value)
    {
        if (Skip(value)) return null;
        if (!AssemblyVersionPattern().IsMatch(value)) return "Use two to four numbers separated by dots, such as 1.0.0.0; the last one or two may be * when Deterministic is off.";
        return value.Split('.').All(part => part == "*" || (int.TryParse(part, out var number) && number <= 65534)) ? null : "Each part must be a number from 0 to 65534.";
    }

    public static string? FileVersion(string value)
    {
        if (Skip(value)) return null;
        if (!FileVersionPattern().IsMatch(value)) return "Use one to four numbers separated by dots, such as 1.0.0.0.";
        return value.Split('.').All(part => int.TryParse(part, out var number) && number <= 65534) ? null : "Each part must be a number from 0 to 65534.";
    }

    /// <summary>A C# namespace: identifiers joined by dots, none of them a keyword.</summary>
    public static string? Namespace(string value)
    {
        if (Skip(value)) return null;
        foreach (var part in value.Split('.'))
        {
            if (part.Length == 0) return "A namespace cannot start or end with a dot, or have two dots in a row.";
            if (!IdentifierPattern().IsMatch(part)) return $"'{part}' is not a C# identifier: start with a letter or _, then use letters, digits and _.";
            if (Keywords.Contains(part)) return $"'{part}' is a C# keyword and cannot be part of a namespace.";
        }
        return null;
    }

    public static string? AssemblyName(string value)
    {
        if (Skip(value)) return null;
        if (value.Trim() != value) return "Remove the spaces at the start or end.";
        if (value.IndexOfAny([.. Path.GetInvalidFileNameChars(), '<', '>', ':', '"', '/', '\\', '|', '?', '*']) >= 0) return "An assembly name cannot contain < > : \" / \\ | ? or *.";
        return value.EndsWith('.') ? "An assembly name cannot end with a dot." : null;
    }

    /// <summary>A package id: letters, digits, dots, dashes and underscores, up to 100 characters.</summary>
    public static string? PackageId(string value) => Skip(value) ? null
        : value.Length > 100 ? "A package id has at most 100 characters."
        : PackageIdPattern().IsMatch(value) ? null : "Use letters, digits, dots, dashes and underscores, such as Contoso.Controls.";

    public static string? Url(string value) => Skip(value) ? null
        : Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? null : "Use a full address that starts with https://.";

    /// <summary>One target framework moniker such as net8.0-windows, net48 or netstandard2.0.</summary>
    public static string? TargetFramework(string value)
    {
        if (Skip(value)) return null;
        return TargetFrameworkPattern().IsMatch(value.Trim()) ? null : $"'{value.Trim()}' is not a target framework. Use one such as net8.0-windows, net8.0 or net48.";
    }

    /// <summary>A semicolon-separated list of target frameworks, each valid and listed once.</summary>
    public static string? TargetFrameworks(string value)
    {
        if (Skip(value)) return null;
        var frameworks = TargetFrameworkCatalog.Split(value);
        if (frameworks.Count == 0) return "Choose at least one target framework.";
        foreach (var framework in frameworks) if (TargetFramework(framework) is { } error) return error;
        return frameworks.Distinct(StringComparer.OrdinalIgnoreCase).Count() == frameworks.Count ? null : "A target framework is listed twice.";
    }

    /// <summary>The .NET Framework version of a legacy project, such as v4.8.</summary>
    public static string? TargetFrameworkVersion(string value) => Skip(value) ? null
        : FrameworkVersionPattern().IsMatch(value) ? null : "Use a .NET Framework version such as v4.8 or v4.7.2.";

    /// <summary>Warning numbers to suppress: CS1591, 1591, NU1701, IDE0005 and the like, separated by semicolons or commas.</summary>
    public static string? WarningList(string value)
    {
        if (Skip(value)) return null;
        foreach (var token in value.Split([';', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (!WarningPattern().IsMatch(token)) return $"'{token}' is not a warning code. Use codes such as CS1591 or 1591, separated by semicolons.";
        return null;
    }

    /// <summary>A path relative to the project, or absolute, that names something with one of the given extensions.</summary>
    public static Func<string, string?> FileWithExtension(params string[] extensions) => value =>
    {
        if (Skip(value)) return null;
        if (value.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return "The path contains characters a path cannot have.";
        return extensions.Any(extension => value.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) ? null : $"Choose a {string.Join(" or ", extensions)} file.";
    };

    public static string? FolderPath(string value) => Skip(value) ? null
        : value.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ? "The path contains characters a path cannot have." : null;

    /// <summary>A fully qualified type name such as Contoso.App or Contoso.Program.</summary>
    public static string? TypeName(string value)
    {
        if (Skip(value)) return null;
        foreach (var part in value.Split('.', '+'))
            if (part.Length == 0 || !IdentifierPattern().IsMatch(part)) return "Use the full name of a type with a Main method, such as Contoso.Program.";
        return null;
    }

    public static string? Text(string value) => value.Contains('\n') || value.Contains('\r') ? "Use a single line." : null;

    [GeneratedRegex(@"^\d+(\.\d+){1,3}(-[0-9A-Za-z][0-9A-Za-z.-]*)?(\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex PackageVersionPattern();

    [GeneratedRegex(@"^\d+\.(\d+|\*)(\.(\d+|\*)){0,2}$")]
    private static partial Regex AssemblyVersionPattern();

    [GeneratedRegex(@"^\d+(\.\d+){0,3}$")]
    private static partial Regex FileVersionPattern();

    [GeneratedRegex(@"^@?[\p{L}_][\p{L}\p{Nd}_]*$")]
    private static partial Regex IdentifierPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.-]*$")]
    private static partial Regex PackageIdPattern();

    [GeneratedRegex(@"^(net\d+\.\d+(-[a-z]+(\d+(\.\d+){0,3})?)?|net[1-4]\d{1,2}|netcoreapp\d\.\d|netstandard\d\.\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex TargetFrameworkPattern();

    [GeneratedRegex(@"^v\d\.\d(\.\d)?$")]
    private static partial Regex FrameworkVersionPattern();

    [GeneratedRegex(@"^([A-Za-z]{1,8})?\d{1,6}$")]
    private static partial Regex WarningPattern();

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default", "delegate",
        "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in",
        "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private",
        "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this",
        "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };
}
