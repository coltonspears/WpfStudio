using System.Text.RegularExpressions;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// The XAML side of "Sync namespaces with folders": an <c>xmlns</c> whose <c>clr-namespace</c> held types that moved now names their
/// new namespace, and an <c>x:Class</c> names its class where it moved. A prefix through which this file uses both types that move
/// and types that stay, or types that move to different namespaces, would need a second prefix; that is a problem for the caller,
/// which leaves those types where they are, and this file is left as it is.
/// </summary>
public static partial class TypeFileXamlSync
{
    /// <summary>
    /// <paramref name="ownerAssembly"/> is the assembly of the project the XAML belongs to, which a <c>clr-namespace</c> without
    /// <c>assembly=</c> names. <paramref name="moved"/> answers the new namespace of a type (assembly, old namespace, name) that
    /// moves, and null for one that stays.
    /// </summary>
    public static (IReadOnlyList<TextEdit> Edits, IReadOnlyList<TypeFileXamlProblem> Problems) Rewrite(string text, string ownerAssembly,
        Func<string, string, string, string?> moved)
    {
        var edits = new List<TextEdit>();
        var problems = new List<TypeFileXamlProblem>();
        foreach (Match declaration in Xmlns().Matches(text))
        {
            var prefix = declaration.Groups["prefix"].Value;
            var value = declaration.Groups["namespace"];
            var assembly = declaration.Groups["assembly"].Success ? declaration.Groups["assembly"].Value.Trim() : ownerAssembly;
            var old = value.Value.Trim();
            var used = Uses(text, prefix);
            var extensions = ExtensionUses(text, prefix);
            var targets = used.Select(name => Resolve(assembly, old, name, extensions.Contains(name), moved)).ToArray();
            var moving = targets.Where(item => item.Target is not null).ToArray();
            if (moving.Length == 0) continue;
            var destinations = moving.Select(item => item.Target!).Distinct(StringComparer.Ordinal).ToArray();
            var staying = targets.Where(item => item.Target is null).Select(item => item.Name).ToArray();
            if (destinations.Length > 1 || staying.Length > 0)
            {
                problems.Add(new(prefix, assembly, old, moving.Select(item => item.Name).ToArray(),
                    destinations.Length > 1 ? $"uses types through {prefix}: that would move to different namespaces"
                        : $"uses {string.Join(", ", staying)} through {prefix}: as well, which stay{(staying.Length == 1 ? "s" : "")} in {old}"));
                continue;
            }
            edits.Add(new TextEdit(value.Index, value.Length, destinations[0]));
        }
        foreach (Match match in XClass().Matches(text))
        {
            var full = match.Groups["class"];
            var dot = full.Value.LastIndexOf('.');
            if (dot <= 0) continue;
            if (moved(ownerAssembly, full.Value[..dot], full.Value[(dot + 1)..]) is { } target)
                edits.Add(new TextEdit(full.Index, dot, target));
        }
        return (edits.OrderBy(edit => edit.Start).ToArray(), problems);
    }

    /// <summary>
    /// The type a name written through a prefix stands for, and its new namespace. <c>{local:Foo}</c> may name <c>FooExtension</c>, as
    /// XAML lets a markup extension drop its suffix, so a moving <c>FooExtension</c> counts for it.
    /// </summary>
    private static (string Name, string? Target) Resolve(string assembly, string space, string name, bool asExtension, Func<string, string, string, string?> moved)
    {
        if (moved(assembly, space, name) is { } target) return (name, target);
        if (asExtension && !name.EndsWith("Extension", StringComparison.Ordinal) && moved(assembly, space, name + "Extension") is { } extension)
            return (name + "Extension", extension);
        return (name, null);
    }

    /// <summary>The names written with <paramref name="prefix"/> in markup extension syntax, <c>{prefix:Name …}</c>.</summary>
    internal static IReadOnlySet<string> ExtensionUses(string text, string prefix)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match use in Regex.Matches(text, @"\{\s*" + Regex.Escape(prefix) + @":(?<name>[\p{L}_][\p{L}\p{Nd}_]*)", RegexOptions.None, TimeSpan.FromSeconds(2)))
            names.Add(use.Groups["name"].Value);
        return names;
    }

    /// <summary>The type names this XAML writes with <paramref name="prefix"/>: elements, markup extensions, attached properties and type values.</summary>
    public static IReadOnlyList<string> Uses(string text, string prefix)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match use in Regex.Matches(text, @"(?<![\w.:-])" + Regex.Escape(prefix) + @":(?<name>[\p{L}_][\p{L}\p{Nd}_]*)", RegexOptions.None, TimeSpan.FromSeconds(2)))
            names.Add(use.Groups["name"].Value);
        return names.ToArray();
    }

    [GeneratedRegex(@"xmlns:(?<prefix>[\w.-]+)\s*=\s*[""']\s*clr-namespace:(?<namespace>[^;""']*)(?:;\s*assembly=(?<assembly>[^;""']*))?[^""']*[""']", RegexOptions.None, 2000)]
    private static partial Regex Xmlns();

    [GeneratedRegex(@"\bx:Class\s*=\s*[""'](?<class>[\p{L}_][\p{L}\p{Nd}_.]*)[""']", RegexOptions.None, 2000)]
    private static partial Regex XClass();
}

/// <summary>Why a prefix of a XAML file cannot follow the move: the types it would have to change, and in words why not.</summary>
public sealed record TypeFileXamlProblem(string Prefix, string Assembly, string Namespace, IReadOnlyList<string> Types, string Reason);
