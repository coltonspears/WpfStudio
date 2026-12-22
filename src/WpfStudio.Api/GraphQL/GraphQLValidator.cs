namespace WpfStudio.Api.GraphQL;

/// <summary>
/// Checks a query document against a schema: unknown fields, arguments, types, fragments and enum values, required
/// arguments left out, selections missing or not allowed, and variables that are not defined or have the wrong type.
/// Without a schema only the syntax and the document's own consistency (fragments, variables) are checked.
/// </summary>
public static class GraphQLValidator
{
    public static IReadOnlyList<GraphQLDiagnostic> Validate(GraphQLDocument document, GraphQLSchema? schema)
    {
        var diagnostics = new List<GraphQLDiagnostic>(document.Errors);
        var walker = new Walker(document, schema, diagnostics);
        var operations = document.Operations.ToList();
        foreach (var operation in operations)
        {
            if (operations.Count > 1 && operation.Name is null)
                diagnostics.Add(new("Name this operation: a document with several operations needs a name for each, to choose which one to send.", operation.Start, Math.Max(1, operation.KeywordEnd - operation.Start)));
            walker.Operation(operation);
        }
        foreach (var group in operations.Where(operation => operation.Name is { IsMissing: false }).GroupBy(operation => operation.Name!.Value).Where(group => group.Count() > 1))
            foreach (var duplicate in group.Skip(1)) diagnostics.Add(new($"There is already an operation named {group.Key}.", duplicate.Name!.Start, duplicate.Name.End - duplicate.Name.Start));
        foreach (var fragment in document.Fragments) walker.Fragment(fragment);
        diagnostics.Sort((a, b) => a.Start.CompareTo(b.Start));
        return diagnostics;
    }

    private sealed class Walker(GraphQLDocument document, GraphQLSchema? schema, List<GraphQLDiagnostic> diagnostics)
    {
        private GraphQLOperation? _operation;
        private HashSet<string>? _used;

        private void Add(string message, GraphQLNode at, GraphQLSeverity severity = GraphQLSeverity.Error) =>
            diagnostics.Add(new(message, at.Start, Math.Max(1, at.End - at.Start), severity));

        public void Operation(GraphQLOperation operation)
        {
            _operation = operation;
            _used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var variable in operation.Variables)
            {
                if (variable.Type is null || schema is null) continue;
                var name = variable.Type.ToTypeRef().NamedType;
                var type = schema.Type(name);
                if (type is null) Add($"There is no type named {name}.{Suggest(name, schema.TypeNames)}", NamedNode(variable.Type));
                else if (!type.IsInput) Add($"${variable.Name.Value} cannot be a {name}: variables take scalars, enums and input types.", NamedNode(variable.Type));
            }
            foreach (var group in operation.Variables.Where(variable => !variable.Name.IsMissing).GroupBy(variable => variable.Name.Value).Where(group => group.Count() > 1))
                foreach (var duplicate in group.Skip(1)) Add($"${group.Key} is defined twice.", duplicate.Name);
            var root = schema?.RootType(operation.Kind);
            if (schema is not null && root is null)
                diagnostics.Add(new($"This server has no {operation.KindKeyword} operations.", operation.Start, Math.Max(1, operation.KeywordEnd - operation.Start)));
            Directives(operation.Directives);
            if (operation.SelectionSet is { } set) SelectionSet(set, root, []);
            foreach (var variable in operation.Variables.Where(variable => !variable.Name.IsMissing && !_used.Contains(variable.Name.Value)))
                Add($"${variable.Name.Value} is not used.", variable.Name, GraphQLSeverity.Warning);
            _operation = null;
            _used = null;
        }

        public void Fragment(GraphQLFragment fragment)
        {
            GraphQLNamedType? type = null;
            if (schema is not null && fragment.TypeCondition is { IsMissing: false } condition)
            {
                type = schema.Type(condition.Value);
                if (type is null) Add($"There is no type named {condition.Value}.{Suggest(condition.Value, schema.TypeNames)}", condition);
                else if (!type.IsComposite) Add($"A fragment cannot be on {condition.Value}: it is a {type.KindLabel}, with no fields to select.", condition);
            }
            Directives(fragment.Directives);
            if (fragment.SelectionSet is { } set) SelectionSet(set, type, [fragment.Name.Value]);
        }

        private static GraphQLNode NamedNode(GraphQLTypeNode type) => type switch
        {
            GraphQLNonNullTypeNode nonNull => NamedNode(nonNull.OfType),
            GraphQLListTypeNode { OfType: { } inner } => NamedNode(inner),
            GraphQLNamedTypeNode named => named.Name,
            _ => type,
        };

        // Fragments being followed, so a fragment that spreads itself is not walked for ever.
        private void SelectionSet(GraphQLSelectionSet set, GraphQLNamedType? type, HashSet<string> following)
        {
            foreach (var selection in set.Selections)
            {
                Directives(selection.Directives);
                switch (selection)
                {
                    case GraphQLField field:
                        Field(field, type, following);
                        break;
                    case GraphQLFragmentSpread spread:
                        {
                            if (spread.Name.IsMissing) break;
                            var fragment = document.Fragment(spread.Name.Value);
                            if (fragment is null)
                            {
                                Add($"There is no fragment named {spread.Name.Value} in this document.", spread.Name);
                                break;
                            }
                            if (schema is not null && type is not null && fragment.TypeCondition is { } condition && schema.Type(condition.Value) is { } conditionType && !Overlaps(type, conditionType))
                                Add($"{spread.Name.Value} is on {condition.Value}, which a {type.Name} can never be.", spread.Name);
                            // Variables a fragment uses count as used by the operation that spreads it.
                            if (_used is not null && fragment.SelectionSet is { } fragmentSet && following.Add(fragment.Name.Value))
                            {
                                CollectVariables(fragmentSet, _used, following);
                                following.Remove(fragment.Name.Value);
                            }
                            break;
                        }
                    case GraphQLInlineFragment inline:
                        {
                            var inner = type;
                            if (schema is not null && inline.TypeCondition is { IsMissing: false } condition)
                            {
                                inner = schema.Type(condition.Value);
                                if (inner is null) Add($"There is no type named {condition.Value}.{Suggest(condition.Value, schema.TypeNames)}", condition);
                                else if (!inner.IsComposite)
                                {
                                    Add($"{condition.Value} is a {inner.KindLabel}, with no fields to select.", condition);
                                    inner = null;
                                }
                                else if (type is not null && !Overlaps(type, inner)) Add($"A {type.Name} can never be a {condition.Value}.", condition);
                            }
                            if (inline.SelectionSet is { } inlineSet) SelectionSet(inlineSet, inner, following);
                            break;
                        }
                }
            }
        }

        private bool Overlaps(GraphQLNamedType a, GraphQLNamedType b)
        {
            if (a.Name == b.Name || schema is null) return true;
            var possible = schema.PossibleTypes(a);
            return schema.PossibleTypes(b).Any(possible.Contains);
        }

        private void CollectVariables(GraphQLSelectionSet set, HashSet<string> used, HashSet<string> following)
        {
            foreach (var selection in set.Selections)
            {
                foreach (var directive in selection.Directives) CollectVariables(directive.Arguments, used);
                switch (selection)
                {
                    case GraphQLField field:
                        CollectVariables(field.Arguments, used);
                        if (field.SelectionSet is { } inner) CollectVariables(inner, used, following);
                        break;
                    case GraphQLInlineFragment { SelectionSet: { } inlineSet }:
                        CollectVariables(inlineSet, used, following);
                        break;
                    case GraphQLFragmentSpread spread when document.Fragment(spread.Name.Value) is { SelectionSet: { } fragmentSet } && following.Add(spread.Name.Value):
                        CollectVariables(fragmentSet, used, following);
                        following.Remove(spread.Name.Value);
                        break;
                }
            }
        }

        private static void CollectVariables(GraphQLArgumentList? arguments, HashSet<string> used)
        {
            if (arguments is null) return;
            foreach (var argument in arguments.Items) CollectVariables(argument.Value, used);
        }

        internal static void CollectVariables(GraphQLValue? value, HashSet<string> used)
        {
            switch (value)
            {
                case GraphQLVariableValue variable:
                    used.Add(variable.Name.Value);
                    break;
                case GraphQLListValue list:
                    foreach (var item in list.Items) CollectVariables(item, used);
                    break;
                case GraphQLObjectValue objectValue:
                    foreach (var field in objectValue.Fields) CollectVariables(field.Value, used);
                    break;
            }
        }

        private void Field(GraphQLField field, GraphQLNamedType? parent, HashSet<string> following)
        {
            if (field.Name.IsMissing) return;
            GraphQLFieldDefinition? definition = null;
            if (schema is not null && parent is not null)
            {
                definition = schema.Field(parent, field.Name.Value);
                if (definition is null)
                {
                    if (parent.Kind == GraphQLTypeKind.Union)
                        Add($"{parent.Name} is a union: select its members' fields inside ... on Member {{ }}, or __typename.", field.Name);
                    else
                        Add($"{parent.Name} has no field {field.Name.Value}.{Suggest(field.Name.Value, parent.Fields.Select(candidate => candidate.Name))}", field.Name);
                }
            }
            Arguments(field.Arguments, definition?.Arguments, field.Name.Value, field.Name);
            var type = definition is null ? null : schema!.Type(definition.Type.NamedType);
            if (type is not null)
            {
                if (type.IsComposite && field.SelectionSet is null)
                    Add($"{field.Name.Value} returns {definition!.Type}: choose its fields between {{ }}.", field.Name);
                else if (type.IsLeaf && field.SelectionSet is not null)
                    Add($"{field.Name.Value} is a {definition!.Type} and has no fields to select.", field.SelectionSet);
            }
            if (field.SelectionSet is { } set) SelectionSet(set, type is { IsComposite: true } ? type : null, following);
        }

        private void Directives(List<GraphQLDirective> directives)
        {
            foreach (var directive in directives)
            {
                if (directive.Name.IsMissing) continue;
                var definition = schema?.Directive(directive.Name.Value);
                if (schema is not null && definition is null) Add($"There is no directive @{directive.Name.Value}.", directive.Name);
                Arguments(directive.Arguments, definition?.Arguments, "@" + directive.Name.Value, directive.Name);
            }
        }

        private void Arguments(GraphQLArgumentList? list, IReadOnlyList<GraphQLInputValue>? definitions, string owner, GraphQLNode at)
        {
            var given = list?.Items ?? [];
            foreach (var argument in given)
            {
                if (argument.Name.IsMissing) continue;
                var definition = definitions?.FirstOrDefault(candidate => candidate.Name == argument.Name.Value);
                if (definitions is not null && definition is null)
                    Add($"{owner} has no argument {argument.Name.Value}.{Suggest(argument.Name.Value, definitions.Select(candidate => candidate.Name))}", argument.Name);
                Value(argument.Value, definition?.Type, argument.Name.Value);
            }
            foreach (var group in given.Where(argument => !argument.Name.IsMissing).GroupBy(argument => argument.Name.Value).Where(group => group.Count() > 1))
                foreach (var duplicate in group.Skip(1)) Add($"{group.Key} is given twice.", duplicate.Name);
            if (definitions is null) return;
            foreach (var required in definitions.Where(definition => definition.IsRequired && !given.Any(argument => argument.Name.Value == definition.Name)))
                Add($"{owner} needs the argument {required.Name} ({required.Type}).", at);
        }

        private void Value(GraphQLValue? value, GraphQLTypeRef? expected, string what)
        {
            if (value is GraphQLVariableValue variable)
            {
                if (variable.Name.IsMissing) return;
                _used?.Add(variable.Name.Value);
                // In a fragment the operation is not known, so its variables cannot be checked.
                if (_operation is null) return;
                var definition = _operation.Variable(variable.Name.Value);
                if (definition is null)
                {
                    Add($"${variable.Name.Value} is not defined: add it to the operation's variables, as (${variable.Name.Value}: Type).", variable);
                    return;
                }
                if (expected is null || definition.Type is null || schema is null) return;
                var actual = definition.Type.ToTypeRef();
                if (!Allowed(actual, definition.DefaultValue is not null and not GraphQLScalarValue { Kind: GraphQLScalarKind.Null }, expected))
                    Add($"${variable.Name.Value} is {actual}, but {what} takes {expected}.", variable);
                return;
            }
            if (value is null || expected is null || schema is null) return;
            if (value is GraphQLScalarValue { Kind: GraphQLScalarKind.Null })
            {
                if (expected.IsNonNull) Add($"{what} cannot be null: it takes {expected}.", value);
                return;
            }
            var nullable = expected.Nullable;
            if (nullable.IsList)
            {
                if (value is GraphQLListValue list) foreach (var item in list.Items) Value(item, nullable.OfType, what);
                else Value(value, nullable.OfType, what); // One value where a list is expected is read as a list of one.
                return;
            }
            var type = schema.Type(nullable.Name);
            if (type is null) return;
            switch (type.Kind)
            {
                case GraphQLTypeKind.Enum:
                    if (value is GraphQLScalarValue { Kind: GraphQLScalarKind.Enum } enumValue)
                    {
                        if (!type.HasEnumValue(enumValue.Text)) Add($"{type.Name} has no value {enumValue.Text}.{Suggest(enumValue.Text, type.EnumValues.Select(candidate => candidate.Name))}", value);
                    }
                    else if (value is GraphQLScalarValue { Kind: GraphQLScalarKind.String } quoted)
                        Add($"Write {type.Name} values without quotes, as {GraphQLLexer.StringValue(new GraphQLToken(GraphQLTokenKind.String, 0, quoted.Text.Length, quoted.Text))}.", value);
                    else Add($"{what} takes a {type.Name} value, such as {type.EnumValues.FirstOrDefault()?.Name ?? "ONE_OF_ITS_VALUES"}.", value);
                    break;
                case GraphQLTypeKind.InputObject:
                    if (value is not GraphQLObjectValue objectValue)
                    {
                        Add($"{what} takes a {type.Name} object, written {{ field: value }}.", value);
                        break;
                    }
                    foreach (var field in objectValue.Fields)
                    {
                        if (field.Name.IsMissing) continue;
                        var fieldDefinition = type.InputField(field.Name.Value);
                        if (fieldDefinition is null) Add($"{type.Name} has no field {field.Name.Value}.{Suggest(field.Name.Value, type.InputFields.Select(candidate => candidate.Name))}", field.Name);
                        Value(field.Value, fieldDefinition?.Type, field.Name.Value);
                    }
                    foreach (var required in type.InputFields.Where(field => field.IsRequired && !objectValue.Fields.Any(given => given.Name.Value == field.Name)))
                        Add($"{type.Name} needs the field {required.Name} ({required.Type}).", value);
                    break;
                case GraphQLTypeKind.Scalar:
                    if (ScalarMismatch(type.Name, value) is { } problem) Add($"{what} takes {type.Name}: {problem}", value);
                    break;
            }
        }

        // Only the built-in scalars are checked: a custom scalar may accept anything.
        private static string? ScalarMismatch(string scalar, GraphQLValue value)
        {
            var kind = (value as GraphQLScalarValue)?.Kind;
            return scalar switch
            {
                "Int" when kind != GraphQLScalarKind.Int => "write a whole number.",
                "Float" when kind is not (GraphQLScalarKind.Int or GraphQLScalarKind.Float) => "write a number.",
                "String" when kind != GraphQLScalarKind.String => "write text in double quotes.",
                "Boolean" when kind != GraphQLScalarKind.Boolean => "write true or false.",
                "ID" when kind is not (GraphQLScalarKind.String or GraphQLScalarKind.Int) => "write text in double quotes or a whole number.",
                _ => null,
            };
        }
    }

    /// <summary>
    /// Whether a variable of one type can be passed where another is expected: the specification's rule, in which a
    /// nullable variable may go where a non-null value is expected only when it has a default.
    /// </summary>
    public static bool Allowed(GraphQLTypeRef variable, bool variableHasDefault, GraphQLTypeRef expected)
    {
        if (expected.IsNonNull && !variable.IsNonNull)
            return variableHasDefault && Compatible(variable, expected.OfType!);
        return Compatible(variable, expected);
    }

    private static bool Compatible(GraphQLTypeRef variable, GraphQLTypeRef expected)
    {
        if (expected.IsNonNull) return variable.IsNonNull && Compatible(variable.OfType!, expected.OfType!);
        if (variable.IsNonNull) return Compatible(variable.OfType!, expected);
        if (expected.IsList) return variable.IsList && Compatible(variable.OfType!, expected.OfType!);
        if (variable.IsList) return false;
        return variable.Name == expected.Name;
    }

    /// <summary>" Did you mean x?" for the closest name, when one is close enough to be a typing slip.</summary>
    internal static string Suggest(string typed, IEnumerable<string> names)
    {
        var candidates = names as IReadOnlyCollection<string> ?? names.ToList();
        string? best = null;
        int bestDistance = int.MaxValue;
        var limit = Math.Max(1, typed.Length / 3);
        foreach (var candidate in candidates)
        {
            if (Math.Abs(candidate.Length - typed.Length) > limit) continue;
            var distance = Distance(typed, candidate);
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }
        if (best is not null && bestDistance <= limit) return $" Did you mean {best}?";
        best = candidates.FirstOrDefault(candidate => candidate.Equals(typed, StringComparison.OrdinalIgnoreCase));
        return best is null ? "" : $" Did you mean {best}?";
    }

    // Edits needed to turn one name into the other, a swap of neighbours counting as one: "nmae" is one from "name".
    private static int Distance(string a, string b)
    {
        var rows = new int[3][];
        for (int r = 0; r < 3; r++) rows[r] = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) rows[1][j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            // Row i is kept in rows[(i + 1) % 3], so row 0 is rows[1].
            var (older, previous, current) = (rows[(i + 2) % 3], rows[i % 3], rows[(i + 1) % 3]);
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                var cost = char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) current[j] = Math.Min(current[j], older[j - 2] + 1);
            }
        }
        return rows[(a.Length + 1) % 3][b.Length];
    }
}
