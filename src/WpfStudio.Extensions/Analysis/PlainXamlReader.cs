using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Lists the types and members that XAML kept as plain text names. An extension can keep it in its code or in a file inside the
/// assembly and load it while it runs, and then neither the tables nor the compiled XAML mention what it uses.
/// </summary>
internal static partial class PlainXamlReader
{
    /// <summary>
    /// What the XAML in an assembly uses from assemblies that it names.
    /// </summary>
    /// <param name="reader">The assembly.</param>
    /// <param name="files">The files inside it.</param>
    /// <returns>The types and members.</returns>
    public static IReadOnlyList<ApiUse> Read(MetadataReader reader, IEnumerable<EmbeddedResource> files)
    {
        var texts = TextsInCode(reader)
            .Concat(files.Where(file => file.Name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)).Select(file => Encoding.UTF8.GetString(file.Content)))
            .Where(text => text.Contains("clr-namespace:", StringComparison.Ordinal) || text.Contains("x:Static", StringComparison.Ordinal))
            .ToList();
        // Code can put XAML together from pieces, with the prefixes declared in another one.
        var shared = texts
            .SelectMany(Prefixes)
            .ToLookup(prefix => prefix.Name, StringComparer.Ordinal);

        return
        [
            .. texts.SelectMany(text =>
            {
                var own = Prefixes(text).ToLookup(prefix => prefix.Name, StringComparer.Ordinal);

                return Use()
                    .Matches(text)
                    .Select(match => ToUse(match, own[match.Groups["prefix"].Value].Concat(shared[match.Groups["prefix"].Value]).FirstOrDefault()))
                    .OfType<ApiUse>();
            })
        ];
    }

    private static IEnumerable<string> TextsInCode(MetadataReader reader)
    {
        for (var handle = reader.GetNextHandle(MetadataTokens.UserStringHandle(0)); !handle.IsNil; handle = reader.GetNextHandle(handle))
        {
            yield return reader.GetUserString(handle);
        }
    }

    private static IEnumerable<Prefix> Prefixes(string text) => Declaration()
        .Matches(text)
        .Select(match => new Prefix(match.Groups["prefix"].Value, match.Groups["space"].Value, match.Groups["assembly"].Value));

    private static ApiUse? ToUse(Match match, Prefix? prefix)
    {
        if (prefix is null)
        {
            return null;
        }

        var member = match.Groups["member"].Value;

        return new ApiUse(prefix.Assembly, $"{prefix.Space}.{match.Groups["type"].Value}", member, "", member.Length == 0 ? ApiUseKind.Type : ApiUseKind.Name);
    }

    [GeneratedRegex("""xmlns:(?<prefix>\w+)\s*=\s*["']clr-namespace:(?<space>[\w.]+);\s*assembly=(?<assembly>[\w.]+)""")]
    private static partial Regex Declaration();

    [GeneratedRegex("""(?:<|\{x:Static\s+(?:Member=)?|\{x:Type\s+(?:TypeName=)?)(?<prefix>\w+):(?<type>\w+)(?:\.(?<member>\w+))?""")]
    private static partial Regex Use();

    private sealed record Prefix(string Name, string Space, string Assembly);
}
