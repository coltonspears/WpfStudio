using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.GraphQL;

/// <summary>A field reached from a root type: <c>query › user › posts › title</c>.</summary>
public sealed record GraphQLFieldPath(GraphQLOperationKind Root, IReadOnlyList<string> Fields)
{
    public override string ToString() => Root.ToString().ToLowerInvariant() + " › " + string.Join(" › ", Fields);
}

/// <summary>A variable a built query needs, which was added to its operation.</summary>
public sealed record GraphQLAddedVariable(string Name, GraphQLTypeRef Type);

/// <summary>The query after an edit, the variables added to it, or why it was left as it was.</summary>
public sealed record GraphQLBuildResult(string Text, IReadOnlyList<GraphQLAddedVariable> AddedVariables, string? Problem = null)
{
    public static GraphQLBuildResult Unchanged(string text, string? problem = null) => new(text, [], problem);
}

/// <summary>
/// Builds a query from fields ticked in the schema explorer. Adding a field edits the text where it belongs, keeping
/// everything else as typed: missing parents are added around it, required arguments become variables of the
/// operation with the argument's type, and a field that returns an object gets <c>id</c> (or <c>__typename</c>) so the
/// query stays valid until its own fields are ticked. Removing a field also removes parents it leaves empty and
/// variables nothing else uses.
/// </summary>
public static class GraphQLQueryBuilder
{
    private const string Step = "  ";

    /// <summary>The operation fields of <paramref name="kind"/> go into: the chosen one when it is of that kind, else the first of that kind.</summary>
    public static GraphQLOperation? Target(GraphQLDocument document, string? operationName, GraphQLOperationKind kind)
    {
        var operations = document.Operations.Where(operation => operation.Kind == kind).ToList();
        if (!string.IsNullOrEmpty(operationName) && operations.FirstOrDefault(operation => operation.Name?.Value == operationName) is { } named) return named;
        return operations.FirstOrDefault();
    }

    public static bool Contains(GraphQLDocument document, string? operationName, GraphQLFieldPath path) =>
        Target(document, operationName, path.Root) is { SelectionSet: { } set } && Chain(set, path.Fields).Count == path.Fields.Count;

    // The fields of the path that are present, from the root down, stopping at the first missing one.
    private static List<GraphQLField> Chain(GraphQLSelectionSet set, IReadOnlyList<string> names)
    {
        var chain = new List<GraphQLField>();
        GraphQLSelectionSet? current = set;
        foreach (var name in names)
        {
            var field = current is null ? null : Find(current, name);
            if (field is null) break;
            chain.Add(field);
            current = field.SelectionSet;
        }
        return chain;
    }

    // A field without an alias first: an aliased copy is usually a second, differently filtered use.
    private static GraphQLField? Find(GraphQLSelectionSet set, string name) =>
        set.Selections.OfType<GraphQLField>().FirstOrDefault(field => field.Name.Value == name && field.Alias is null)
        ?? set.Selections.OfType<GraphQLField>().FirstOrDefault(field => field.Name.Value == name);

    public static GraphQLBuildResult Add(string text, GraphQLSchema schema, string? operationName, GraphQLFieldPath path)
    {
        if (path.Fields.Count == 0) return GraphQLBuildResult.Unchanged(text);
        var root = schema.RootType(path.Root);
        if (root is null) return GraphQLBuildResult.Unchanged(text, $"This server has no {path.Root.ToString().ToLowerInvariant()} type.");
        var walked = root;
        for (int i = 0; i < path.Fields.Count; i++)
        {
            if (schema.Field(walked, path.Fields[i]) is not { } field) return GraphQLBuildResult.Unchanged(text, $"{walked.Name} has no field {path.Fields[i]}.");
            if (i + 1 < path.Fields.Count && schema.Type(field.Type.NamedType) is { IsComposite: true } next) walked = next;
            else if (i + 1 < path.Fields.Count) return GraphQLBuildResult.Unchanged(text, $"{path.Fields[i]} has no fields to select.");
        }
        var document = GraphQLDocument.Parse(text);
        var operation = Target(document, operationName, path.Root);
        if (operation is null) return AddOperation(text, document, schema, root, path);
        if (operation.SelectionSet is not { IsClosed: true } set || operation.VariableList is GraphQLArgumentList { IsClosed: false })
            return GraphQLBuildResult.Unchanged(text, "Close the braces of the operation first, so the field goes in the right place.");
        var variables = new VariableNames(operation);
        var edits = new List<(int At, int Remove, string Insert)>();
        var type = root;
        for (int i = 0; i < path.Fields.Count; i++)
        {
            var name = path.Fields[i];
            if (schema.Field(type, name) is not { } definition) return GraphQLBuildResult.Unchanged(text, $"{type.Name} has no field {name}.");
            var existing = Find(set, name);
            if (existing is null)
            {
                edits.Add(InsertInto(text, set, indent => RenderField(schema, type, path.Fields, i, indent, Multiline(text, set), variables)));
                break;
            }
            if (i == path.Fields.Count - 1) return GraphQLBuildResult.Unchanged(text);
            if (schema.Type(definition.Type.NamedType) is not { IsComposite: true } next) return GraphQLBuildResult.Unchanged(text, $"{name} has no fields to select.");
            if (existing.SelectionSet is null)
            {
                var multiline = Multiline(text, set);
                var indent = LineIndent(text, existing.Start);
                var child = RenderField(schema, next, path.Fields, i + 1, indent + Step, multiline, variables);
                edits.Add((existing.End, 0, multiline ? " {\n" + indent + Step + child + "\n" + indent + "}" : " { " + child + " }"));
                break;
            }
            if (!existing.SelectionSet.IsClosed) return GraphQLBuildResult.Unchanged(text, "Close the braces of the query first, so the field goes in the right place.");
            set = existing.SelectionSet;
            type = next;
        }
        if (variables.Added.Count > 0) edits.Add(VariableEdit(operation, variables.Added));
        return new GraphQLBuildResult(LineEndingsOf(text, Apply(text, edits)), variables.Added);
    }

    // A document with several operations may not hold an unnamed one, so beside others the new operation is named after its
    // first field, and an unnamed operation already there is named after its own; nothing else in the text changes.
    private static GraphQLBuildResult AddOperation(string text, GraphQLDocument document, GraphQLSchema schema, GraphQLNamedType root, GraphQLFieldPath path)
    {
        var variables = new VariableNames(null);
        var body = RenderField(schema, root, path.Fields, 0, Step, multiline: true, variables);
        var keyword = path.Root.ToString().ToLowerInvariant();
        var operations = document.Operations.ToList();
        var edits = new List<(int At, int Remove, string Insert)>();
        var name = "";
        if (operations.Count > 0)
        {
            var taken = new HashSet<string>(operations.Where(operation => operation.Name is { IsMissing: false }).Select(operation => operation.Name!.Value), StringComparer.Ordinal);
            foreach (var unnamed in operations.Where(operation => operation.Name is not { IsMissing: false }))
            {
                var given = Unique(OperationName(unnamed.SelectionSet?.Selections.OfType<GraphQLField>().FirstOrDefault()?.Name.Value, unnamed.KindKeyword), taken);
                edits.Add(unnamed.IsShorthand ? (unnamed.Start, 0, "query " + given + " ") : (unnamed.KeywordEnd, 0, " " + given));
            }
            name = " " + Unique(OperationName(path.Fields[0], keyword), taken);
        }
        var header = keyword + name + (variables.Added.Count > 0 ? "(" + Definitions(variables.Added) + ")" : "");
        var kept = Apply(text, edits).TrimEnd();
        return new GraphQLBuildResult(LineEndingsOf(text, (kept.Length > 0 ? kept + "\n\n" : "") + header + " {\n" + Step + body + "\n}"), variables.Added);
    }

    // deleteUser becomes DeleteUser; a field such as __typename falls back to the operation's kind.
    private static string OperationName(string? field, string keyword)
    {
        var name = (field ?? "").TrimStart('_');
        if (name.Length == 0) name = keyword;
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    private static string Unique(string name, HashSet<string> taken)
    {
        var unique = name;
        for (var number = 2; !taken.Add(unique); number++) unique = name + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return unique;
    }

    /// <summary>New lines are written as \n; a query typed with \r\n (as the editor does on Windows) keeps \r\n throughout.</summary>
    internal static string LineEndingsOf(string original, string result) =>
        original.Contains("\r\n", StringComparison.Ordinal) ? result.ReplaceLineEndings("\r\n") : result;

    private static string Definitions(IEnumerable<GraphQLAddedVariable> variables) => string.Join(", ", variables.Select(variable => "$" + variable.Name + ": " + variable.Type));

    private static (int, int, string) VariableEdit(GraphQLOperation operation, IReadOnlyList<GraphQLAddedVariable> added)
    {
        var definitions = Definitions(added);
        if (operation.VariableList is { } list) return (list.End - 1, 0, (operation.Variables.Count > 0 ? ", " : "") + definitions);
        if (operation.IsShorthand) return (operation.Start, 0, "query(" + definitions + ") ");
        return (operation.Name?.End ?? operation.KeywordEnd, 0, "(" + definitions + ")");
    }

    private static bool Multiline(string text, GraphQLSelectionSet set) => text.AsSpan(set.Start, set.End - set.Start).IndexOf('\n') >= 0;

    // The new field goes last in the braces: on its own line for a multi-line selection, before the } for a one-line one.
    private static (int, int, string) InsertInto(string text, GraphQLSelectionSet set, Func<string, string> render)
    {
        int close = set.End - 1;
        if (set.Selections is [GraphQLField { Name.Value: "__typename", Alias: null, Arguments: null, SelectionSet: null, Directives.Count: 0 } placeholder])
            return (placeholder.Start, placeholder.End - placeholder.Start, render(LineIndent(text, placeholder.Start)));
        int trimmed = close;
        while (trimmed > set.Start + 1 && text[trimmed - 1] is ' ' or '\t') trimmed--;
        if (!Multiline(text, set)) return (trimmed, close - trimmed, " " + render("") + " ");
        var closeIndent = LineIndent(text, close);
        var childIndent = set.Selections.Count > 0 ? LineIndent(text, set.Selections[^1].Start) : closeIndent + Step;
        if (trimmed > 0 && text[trimmed - 1] == '\n') return (trimmed, 0, childIndent + render(childIndent) + "\n");
        return (trimmed, close - trimmed, "\n" + childIndent + render(childIndent) + "\n" + closeIndent);
    }

    // The white space at the start of the line an offset is on.
    private static string LineIndent(string text, int offset)
    {
        int start = Math.Min(offset, text.Length);
        while (start > 0 && text[start - 1] is not ('\n' or '\r')) start--;
        int end = start;
        while (end < text.Length && text[end] is ' ' or '\t') end++;
        return text[start..end];
    }

    private static string RenderField(GraphQLSchema schema, GraphQLNamedType parent, IReadOnlyList<string> names, int index, string indent, bool multiline, VariableNames variables)
    {
        var definition = schema.Field(parent, names[index]) ?? throw new InvalidOperationException(parent.Name + " has no field " + names[index]);
        var builder = new StringBuilder(definition.Name);
        var required = definition.Arguments.Where(argument => argument.IsRequired).ToList();
        if (required.Count > 0)
            builder.Append('(').AppendJoin(", ", required.Select(argument => argument.Name + ": $" + variables.Allocate(argument.Name, argument.Type))).Append(')');
        if (schema.Type(definition.Type.NamedType) is not { IsComposite: true } type) return builder.ToString();
        var child = index + 1 < names.Count && schema.Field(type, names[index + 1]) is not null
            ? RenderField(schema, type, names, index + 1, indent + Step, multiline, variables)
            : DefaultSelection(type);
        return builder.Append(multiline ? " {\n" + indent + Step + child + "\n" + indent + "}" : " { " + child + " }").ToString();
    }

    private static string DefaultSelection(GraphQLNamedType type) =>
        type.Field("id") is { } id && id.Arguments.All(argument => !argument.IsRequired) && !id.Type.Nullable.IsList ? "id" : "__typename";

    private static string Apply(string text, List<(int At, int Remove, string Insert)> edits)
    {
        var builder = new StringBuilder(text);
        foreach (var (at, remove, insert) in edits.OrderByDescending(edit => edit.At))
        {
            builder.Remove(at, remove);
            builder.Insert(at, insert);
        }
        return builder.ToString();
    }

    /// <summary>Variable names for required arguments: the argument's own name, reused when the operation already has it with the same type.</summary>
    private sealed class VariableNames(GraphQLOperation? operation)
    {
        private readonly Dictionary<string, string> _existing = operation?.Variables.Where(variable => !variable.Name.IsMissing)
            .GroupBy(variable => variable.Name.Value).ToDictionary(group => group.Key, group => group.First().Type?.ToTypeRef().ToString() ?? "", StringComparer.Ordinal)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);

        public List<GraphQLAddedVariable> Added { get; } = [];

        public string Allocate(string name, GraphQLTypeRef type)
        {
            var wanted = type.ToString();
            for (int n = 1; ; n++)
            {
                var candidate = n == 1 ? name : name + n;
                if (_existing.TryGetValue(candidate, out var existingType))
                {
                    if (existingType == wanted) return candidate;
                    continue;
                }
                if (Added.FirstOrDefault(added => added.Name == candidate) is { } already)
                {
                    if (already.Type.ToString() == wanted) return candidate;
                    continue;
                }
                Added.Add(new GraphQLAddedVariable(candidate, type));
                return candidate;
            }
        }
    }

    public static GraphQLBuildResult Remove(string text, string? operationName, GraphQLFieldPath path)
    {
        var document = GraphQLDocument.Parse(text);
        if (Target(document, operationName, path.Root) is not { SelectionSet: { } set }) return GraphQLBuildResult.Unchanged(text);
        var chain = Chain(set, path.Fields);
        if (chain.Count != path.Fields.Count || chain.Count == 0) return GraphQLBuildResult.Unchanged(text);
        // A parent left with nothing selected goes too, up to the field just below the operation.
        int victim = chain.Count - 1;
        while (victim > 0 && chain[victim - 1].SelectionSet is { Selections.Count: 1 }) victim--;
        var removed = new HashSet<string>(StringComparer.Ordinal);
        CollectVariables(chain[victim], removed);
        var result = RemoveSpan(text, chain[victim].Start, chain[victim].End);
        foreach (var name in removed) result = RemoveVariableIfUnused(result, operationName, path.Root, name);
        return new GraphQLBuildResult(LineEndingsOf(text, result), []);
    }

    private static void CollectVariables(GraphQLField field, HashSet<string> names)
    {
        foreach (var argument in field.Arguments?.Items ?? []) Collect(argument.Value, names);
        foreach (var directive in field.Directives)
            foreach (var argument in directive.Arguments?.Items ?? []) Collect(argument.Value, names);
        foreach (var selection in field.SelectionSet?.Selections ?? [])
        {
            if (selection is GraphQLField child) CollectVariables(child, names);
            else if (selection is GraphQLInlineFragment { SelectionSet: { } inner })
                foreach (var nested in inner.Selections.OfType<GraphQLField>()) CollectVariables(nested, names);
        }
    }

    private static void Collect(GraphQLValue? value, HashSet<string> names)
    {
        switch (value)
        {
            case GraphQLVariableValue variable:
                names.Add(variable.Name.Value);
                break;
            case GraphQLListValue list:
                foreach (var item in list.Items) Collect(item, names);
                break;
            case GraphQLObjectValue objectValue:
                foreach (var field in objectValue.Fields) Collect(field.Value, names);
                break;
        }
    }

    private static string RemoveVariableIfUnused(string text, string? operationName, GraphQLOperationKind kind, string name)
    {
        var document = GraphQLDocument.Parse(text);
        if (Target(document, operationName, kind) is not { VariableList: { } list } operation) return text;
        var index = operation.Variables.FindIndex(variable => variable.Name.Value == name);
        if (index < 0) return text;
        // Still used by the operation or by any fragment (which it may spread): kept.
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in operation.SelectionSet?.Selections.OfType<GraphQLField>() ?? []) CollectVariables(field, used);
        foreach (var directive in operation.Directives) foreach (var argument in directive.Arguments?.Items ?? []) Collect(argument.Value, used);
        if (operation.SelectionSet is { } set)
            foreach (var inline in set.Selections.OfType<GraphQLInlineFragment>())
                foreach (var field in inline.SelectionSet?.Selections.OfType<GraphQLField>() ?? []) CollectVariables(field, used);
        foreach (var fragment in document.Fragments)
            foreach (var field in fragment.SelectionSet?.Selections.OfType<GraphQLField>() ?? []) CollectVariables(field, used);
        if (used.Contains(name)) return text;
        var variables = operation.Variables;
        if (variables.Count == 1) return text.Remove(list.Start, list.End - list.Start);
        return index > 0
            ? text.Remove(variables[index - 1].End, variables[index].End - variables[index - 1].End)
            : text.Remove(variables[0].Start, variables[1].Start - variables[0].Start);
    }

    // A selection on lines of its own takes those lines with it; one sharing a line takes the spaces after it.
    private static string RemoveSpan(string text, int start, int end)
    {
        int lineStart = start;
        while (lineStart > 0 && text[lineStart - 1] is ' ' or '\t') lineStart--;
        int after = end;
        while (after < text.Length && text[after] is ' ' or '\t' or ',') after++;
        bool ownLine = (lineStart == 0 || text[lineStart - 1] == '\n') && (after == text.Length || text[after] is '\r' or '\n');
        if (!ownLine) return text.Remove(start, after - start);
        if (after < text.Length && text[after] == '\r') after++;
        if (after < text.Length && text[after] == '\n') after++;
        return text.Remove(lineStart, after - lineStart);
    }

    /// <summary>
    /// Adds the new variables to the variables' JSON with a value of the right kind to fill in. JSON that cannot be read
    /// is left alone, since the person is in the middle of typing it.
    /// </summary>
    public static string AddToVariables(string json, IEnumerable<GraphQLAddedVariable> variables, GraphQLSchema? schema)
    {
        JsonObject values;
        if (json.Trim().Length == 0) values = [];
        else
        {
            try
            {
                if (JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) is not JsonObject parsed) return json;
                values = parsed;
            }
            catch (JsonException)
            {
                return json;
            }
        }
        var changed = false;
        foreach (var variable in variables)
        {
            if (values.ContainsKey(variable.Name)) continue;
            values[variable.Name] = Placeholder(variable.Type, schema);
            changed = true;
        }
        return changed ? values.ToJsonString(ApiJson.Readable) : json;
    }

    private static JsonNode? Placeholder(GraphQLTypeRef type, GraphQLSchema? schema)
    {
        var nullable = type.Nullable;
        if (nullable.IsList) return new JsonArray();
        var named = schema?.Type(nullable.Name);
        return nullable.Name switch
        {
            "Int" or "Float" => JsonValue.Create(0),
            "Boolean" => JsonValue.Create(false),
            "String" or "ID" => JsonValue.Create(""),
            _ when named?.Kind == GraphQLTypeKind.Enum && named.EnumValues.Count > 0 => JsonValue.Create(named.EnumValues[0].Name),
            _ when named?.Kind == GraphQLTypeKind.InputObject => new JsonObject(),
            _ => null,
        };
    }
}
