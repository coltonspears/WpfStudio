using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>A match in one document, ready to show or to replace.</summary>
internal sealed record StructuralSearchFound(StructuralSearchMatch Match, StructuralSearchRawMatch Raw);

/// <summary>
/// A structural search request read once: the pattern, what each placeholder stands for, its constraints, and the replacement.
/// It searches one document at a time; the engine chooses the documents.
/// </summary>
internal sealed class StructuralSearchQuery
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    private StructuralSearchQuery(StructuralSearchPattern pattern, IReadOnlyDictionary<string, StructuralSearchSpec> specs, string? replacement)
    {
        Pattern = pattern;
        Specs = specs;
        Replacement = replacement;
    }

    public StructuralSearchPattern Pattern { get; }
    public IReadOnlyDictionary<string, StructuralSearchSpec> Specs { get; }
    /// <summary>The replacement text, null for a search only.</summary>
    public string? Replacement { get; }
    public bool NeedsSemantics => Specs.Values.Any(spec => spec.TypeName is { Length: > 0 });

    /// <summary>
    /// Reads the request. The analysis always comes back; the query only when the pattern, the constraints and the replacement
    /// can all be used. Type names are not resolved here: that needs the projects (see <see cref="ResolveTypes"/>).
    /// </summary>
    public static (StructuralSearchAnalysis Analysis, StructuralSearchQuery? Query) Read(StructuralSearchRequest request)
    {
        var pattern = StructuralSearchPattern.Read(request.Pattern, out var error);
        if (pattern is null) return (new(null, error, null, []), null);
        var requested = (request.Placeholders ?? []).GroupBy(item => item.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
        var replacement = string.IsNullOrWhiteSpace(request.Replacement) ? null : request.Replacement;
        var used = replacement is null ? [] : StructuralSearchPattern.PlaceholderSyntax().Matches(replacement).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var specs = new Dictionary<string, StructuralSearchSpec>(StringComparer.Ordinal);
        var infos = new List<StructuralSearchPlaceholderInfo>();
        string? constraintError = null;
        foreach (var name in pattern.Names)
        {
            var possible = pattern.Possible[name];
            var kind = requested.TryGetValue(name, out var asked) && possible.Contains(asked.Kind) ? asked.Kind : pattern.DefaultKinds[name];
            Regex? regex = null;
            if (asked?.TextPattern is { Length: > 0 } text)
            {
                try
                {
                    regex = new Regex(text, RegexOptions.CultureInvariant, RegexTimeout);
                }
                catch (ArgumentException exception)
                {
                    constraintError ??= $"The text rule of ${name}$ is not a valid regular expression: {exception.Message}";
                }
            }
            bool expression = kind == StructuralSearchPlaceholderKind.Expression;
            var typeName = expression ? asked?.TypeName?.Trim() : null;
            specs[name] = new(name, kind, regex, string.IsNullOrEmpty(typeName) ? null : typeName, expression ? asked?.Literal ?? StructuralSearchLiteral.Any : StructuralSearchLiteral.Any);
            infos.Add(new(name, possible, kind, used.Contains(name)));
        }
        string? replacementError = replacement is null ? null : pattern.CheckReplacement(replacement);
        var analysis = new StructuralSearchAnalysis(StructuralSearchPattern.ReadAsText(pattern.Shape), constraintError, replacementError, infos);
        return (analysis, constraintError is null && replacementError is null ? new(pattern, specs, replacement) : null);
    }

    /// <summary>Says for each type constraint whether its name resolves in any of the given compilations.</summary>
    public static async Task<StructuralSearchAnalysis> ResolveTypes(StructuralSearchAnalysis analysis, IReadOnlyList<StructuralSearchPlaceholder>? placeholders,
        IEnumerable<Project> projects, CancellationToken token)
    {
        var asked = (placeholders ?? []).Where(item => item.TypeName is { Length: > 0 }).ToDictionary(item => item.Name, item => item.TypeName!.Trim(), StringComparer.Ordinal);
        if (asked.Count == 0) return analysis;
        var resolved = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            if (resolved.Count == asked.Count) break;
            if (await project.GetCompilationAsync(token).ConfigureAwait(false) is not { } compilation) continue;
            foreach (var (name, typeName) in asked)
                if (!resolved.ContainsKey(name) && StructuralSearchTypes.Resolve(compilation, typeName) is { } type)
                    resolved[name] = type.ToDisplayString();
        }
        var infos = analysis.Placeholders.Select(info =>
        {
            if (info.Kind != StructuralSearchPlaceholderKind.Expression || !asked.TryGetValue(info.Name, out var typeName)) return info;
            return resolved.TryGetValue(info.Name, out var display)
                ? info with { TypeStatus = $"Found: {display}", TypeResolved = true }
                : info with { TypeStatus = $"No loaded project knows {typeName}. Write the full name, such as System.Threading.Tasks.Task, or a C# keyword such as string." };
        }).ToArray();
        return analysis with { Placeholders = infos };
    }

    /// <summary>
    /// False when the text cannot hold a match: it lacks one of the identifiers or keywords every match contains. A file
    /// that writes identifiers with Unicode escapes is always searched, since its text may spell a name another way.
    /// </summary>
    public bool MayMatch(string text)
    {
        if (text.Contains("\\u", StringComparison.Ordinal) || text.Contains("\\U", StringComparison.Ordinal)) return true;
        foreach (var word in Pattern.RequiredWords)
            if (!text.Contains(word, StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>The matches in one document, the type constraints checked, each with a key that finds it again after edits elsewhere.</summary>
    public async Task<IReadOnlyList<StructuralSearchFound>> FindAsync(Document document, SourceText text, string fileHash, CancellationToken token)
    {
        if (await document.GetSyntaxRootAsync(token).ConfigureAwait(false) is not { } root) return [];
        var raw = new StructuralSearchMatcher(Pattern, Specs).Find(root, token);
        if (raw.Count == 0) return [];
        if (raw.Any(match => match.TypeChecks.Count != 0))
        {
            var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false);
            var types = new Dictionary<string, INamedTypeSymbol?>(StringComparer.Ordinal);
            raw = [.. raw.Where(match => match.TypeChecks.All(check =>
            {
                if (model is null) return false;
                if (!types.TryGetValue(check.TypeName, out var wanted)) types[check.TypeName] = wanted = StructuralSearchTypes.Resolve(model.Compilation, check.TypeName);
                return wanted is not null && StructuralSearchTypes.IsOrDerives(model.GetTypeInfo(check.Expression, token).Type, wanted);
            }))];
        }
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var found = new List<StructuralSearchFound>(raw.Count);
        foreach (var match in raw)
        {
            var matched = text.ToString(match.Span);
            var textKey = Hash(matched)[..16];
            int occurrence = occurrences.TryGetValue(textKey, out var count) ? count : 0;
            occurrences[textKey] = occurrence + 1;
            var position = text.Lines.GetLinePosition(match.Span.Start);
            var bindings = Pattern.Names.Where(match.Bindings.ContainsKey)
                .Select(name => new StructuralSearchBinding(name, Shorten(match.Bindings[name].Text(text), 80))).ToArray();
            found.Add(new(new(document.FilePath!, match.Span.Start, match.Span.Length, position.Line + 1, position.Character + 1, Shorten(matched, 160),
                bindings, $"{occurrence}:{textKey}", fileHash, document.Project.Name), match));
        }
        return found;
    }

    /// <summary>The first line of some code, trimmed, with an ellipsis where it was cut.</summary>
    internal static string Shorten(string code, int length)
    {
        var trimmed = code.Trim();
        int lineEnd = trimmed.IndexOfAny(['\r', '\n']);
        var first = lineEnd < 0 ? trimmed : trimmed[..lineEnd].TrimEnd() + " …";
        return first.Length <= length ? first : first[..(length - 1)] + "…";
    }

    /// <summary>The same hash the engine gives a file's text, which the change review checks before it applies an edit.</summary>
    internal static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

/// <summary>Type names as a type constraint writes them, and whether an expression's type is or derives from one.</summary>
internal static class StructuralSearchTypes
{
    private static readonly Dictionary<string, SpecialType> Keywords = new(StringComparer.Ordinal)
    {
        ["object"] = SpecialType.System_Object, ["string"] = SpecialType.System_String, ["bool"] = SpecialType.System_Boolean, ["char"] = SpecialType.System_Char,
        ["byte"] = SpecialType.System_Byte, ["sbyte"] = SpecialType.System_SByte, ["short"] = SpecialType.System_Int16, ["ushort"] = SpecialType.System_UInt16,
        ["int"] = SpecialType.System_Int32, ["uint"] = SpecialType.System_UInt32, ["long"] = SpecialType.System_Int64, ["ulong"] = SpecialType.System_UInt64,
        ["float"] = SpecialType.System_Single, ["double"] = SpecialType.System_Double, ["decimal"] = SpecialType.System_Decimal,
        ["nint"] = SpecialType.System_IntPtr, ["nuint"] = SpecialType.System_UIntPtr
    };

    /// <summary>A C# keyword, a full metadata name, or a full name with type arguments written C#'s way (<c>System.Collections.Generic.List&lt;T&gt;</c>).</summary>
    public static INamedTypeSymbol? Resolve(Compilation compilation, string name)
    {
        name = name.Trim();
        if (name.StartsWith("global::", StringComparison.Ordinal)) name = name["global::".Length..];
        if (Keywords.TryGetValue(name, out var special)) return compilation.GetSpecialType(special);
        int open = name.IndexOf('<');
        if (open > 0 && name.EndsWith('>'))
        {
            int arity = 1, depth = 0;
            foreach (var character in name[(open + 1)..^1])
            {
                if (character == '<') depth++;
                else if (character == '>') depth--;
                else if (character == ',' && depth == 0) arity++;
            }
            name = name[..open] + "`" + arity;
        }
        return compilation.GetTypeByMetadataName(name);
    }

    public static bool IsOrDerives(ITypeSymbol? type, INamedTypeSymbol wanted)
    {
        if (type is null or IErrorTypeSymbol) return false;
        if (type is ITypeParameterSymbol parameter) return parameter.ConstraintTypes.Any(constraint => IsOrDerives(constraint, wanted));
        for (var current = type; current is not null; current = current.BaseType)
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, wanted.OriginalDefinition)) return true;
        return type.AllInterfaces.Any(item => SymbolEqualityComparer.Default.Equals(item.OriginalDefinition, wanted.OriginalDefinition));
    }
}
