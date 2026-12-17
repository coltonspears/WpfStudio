namespace WpfStudio.Core.Wpf;

/// <summary>The kinds of C# file Solution Explorer's Add menu creates.</summary>
public enum CodeItemKind { Class, Interface, Record, Enum, Struct }

/// <summary>A new file's text and where the caret goes once it is open: inside the type, where the first member is typed.</summary>
public sealed record CodeFile(string Text, int CaretOffset);

/// <summary>
/// The text of a new C# type. Lines end in \n; the caller converts them when it writes the file. No usings are written:
/// an empty type needs none, with or without implicit usings, and with or without nullable annotations.
/// </summary>
public static class CodeFileTemplates
{
    public static CodeFile Create(CodeItemKind kind, string ns, string name, bool fileScopedNamespace)
    {
        // A positional record is the usual one, so the caret waits between its parentheses.
        var declaration = kind switch
        {
            CodeItemKind.Interface => $"public interface {name}",
            CodeItemKind.Record => $"public record {name}(",
            CodeItemKind.Enum => $"public enum {name}",
            CodeItemKind.Struct => $"public struct {name}",
            _ => $"public class {name}"
        };
        var indent = fileScopedNamespace || ns.Length == 0 ? "" : "    ";
        var head = ns.Length == 0 ? "" : fileScopedNamespace ? $"namespace {ns};\n\n" : $"namespace {ns}\n{{\n";
        var tail = ns.Length == 0 || fileScopedNamespace ? "" : "}\n";
        if (kind == CodeItemKind.Record)
        {
            var before = head + indent + declaration;
            return new(before + ");\n" + tail, before.Length);
        }
        var body = head + indent + declaration + "\n" + indent + "{\n" + indent + "    ";
        return new(body + "\n" + indent + "}\n" + tail, body.Length);
    }

    /// <summary>
    /// Whether a project's compiler accepts <c>namespace X;</c>, which came with C# 10. MSBuild evaluates LangVersion to a
    /// number for the usual projects; where it has none, or a word such as latest, the target framework's default decides:
    /// .NET 6 and later default to C# 10 or newer, .NET Framework, .NET Core 3.1 and .NET Standard do not.
    /// </summary>
    public static bool SupportsFileScopedNamespaces(string? languageVersion, string? targetFramework)
    {
        var language = (languageVersion ?? "").Trim();
        if (decimal.TryParse(language, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var version)) return version >= 10;
        var framework = (targetFramework ?? "").Trim().ToLowerInvariant();
        // A word that names the newest compiler still means the SDK's own, which is what the framework check below estimates.
        if (!framework.StartsWith("net", StringComparison.Ordinal) || framework.StartsWith("netstandard", StringComparison.Ordinal) || framework.StartsWith("netcoreapp", StringComparison.Ordinal)) return false;
        var digits = new string(framework.AsSpan(3).ToArray().TakeWhile(character => char.IsDigit(character) || character == '.').ToArray());
        // net48 and net472 carry no dot; net6.0 and later always do.
        return digits.Contains('.') && int.TryParse(digits.Split('.')[0], out var major) && major >= 6;
    }
}
