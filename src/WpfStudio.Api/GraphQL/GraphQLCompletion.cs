namespace WpfStudio.Api.GraphQL;

public enum GraphQLCompletionKind { Field, Argument, InputField, EnumValue, Variable, Fragment, Type, Keyword, Directive }

/// <summary>One entry of the completion list: what is shown, what is inserted, its type and its description.</summary>
public sealed record GraphQLCompletionItem(string Label, GraphQLCompletionKind Kind, string Detail = "", string Description = "", string? Insert = null, bool IsDeprecated = false)
{
    public string InsertText => Insert ?? Label;
}

/// <summary>The entries for a caret position, and the word around the caret that the chosen entry replaces.</summary>
public sealed record GraphQLCompletionResult(int ReplaceStart, int ReplaceLength, IReadOnlyList<GraphQLCompletionItem> Items)
{
    public static GraphQLCompletionResult None(int caret) => new(caret, 0, []);
}

/// <summary>
/// What can be typed at the caret of a query document: the fields of the type being selected from, arguments, enum
/// values, variables, fragment names, types after <c>on</c>, directives and keywords. The document is small and parsed
/// again; the schema is only looked up.
/// </summary>
public static class GraphQLCompletion
{
    private static readonly string[] TopLevelKeywords = ["query", "mutation", "subscription", "fragment"];

    public static GraphQLCompletionResult Complete(GraphQLSchema? schema, string text, int caret) => Complete(schema, GraphQLDocument.Parse(text), caret);

    public static GraphQLCompletionResult Complete(GraphQLSchema? schema, GraphQLDocument document, int caret)
    {
        var text = document.Text;
        caret = Math.Clamp(caret, 0, text.Length);
        int start = caret, end = caret;
        while (start > 0 && GraphQLLexer.IsNamePart(text[start - 1])) start--;
        while (end < text.Length && GraphQLLexer.IsNamePart(text[end])) end++;
        // Inside a comment or a string nothing is offered.
        if (InCommentOrString(text, start)) return GraphQLCompletionResult.None(caret);
        var before = start > 0 ? text[start - 1] : '\0';
        var context = new Context(schema, document, start, end - start, before);
        var items = Find(context, caret);
        return new GraphQLCompletionResult(start, end - start, items);
    }

    private sealed record Context(GraphQLSchema? Schema, GraphQLDocument Document, int Start, int Length, char Before)
    {
        public GraphQLOperation? Operation { get; set; }
    }

    private static List<GraphQLCompletionItem> Find(Context context, int caret)
    {
        var definition = context.Document.Definitions.LastOrDefault(definition => definition.Start <= caret && caret <= definition.End && caret > definition.Start);
        if (context.Before == '@') return Directives(context);
        if (definition is null) return context.Before == '$' ? [] : TopLevelKeywords.Select(keyword => new GraphQLCompletionItem(keyword, GraphQLCompletionKind.Keyword)).ToList();
        var schema = context.Schema;
        if (definition is GraphQLOperation operation)
        {
            context.Operation = operation;
            if (operation.VariableList is { } list && caret > list.Start && caret <= list.End && (operation.SelectionSet is null || caret <= operation.SelectionSet.Start))
            {
                var variable = operation.Variables.LastOrDefault(variable => variable.Start < caret);
                if (variable is not null && variable.ColonEnd >= 0 && caret >= variable.ColonEnd && (variable.Type is null || caret <= variable.Type.End) && context.Before != '$')
                    return InputTypes(schema);
                return [];
            }
            if (operation.SelectionSet is { } set && set.Encloses(caret)) return InSelectionSet(context, set, schema?.RootType(operation.Kind), caret);
            return [];
        }
        var fragment = (GraphQLFragment)definition;
        if (fragment.OnEnd >= 0 && caret >= fragment.OnEnd && (fragment.SelectionSet is null || caret <= fragment.SelectionSet.Start) && (fragment.TypeCondition is null || caret <= fragment.TypeCondition.End))
            return CompositeTypes(schema, null);
        if (fragment.SelectionSet is { } fragmentSet && fragmentSet.Encloses(caret))
            return InSelectionSet(context, fragmentSet, schema?.Type(fragment.TypeCondition?.Value), caret);
        return [];
    }

    private static List<GraphQLCompletionItem> InSelectionSet(Context context, GraphQLSelectionSet set, GraphQLNamedType? type, int caret)
    {
        var schema = context.Schema;
        // "... on " with the type still to come: the fragment ends at "on", but the caret is past it.
        if (set.Selections.LastOrDefault(selection => selection.Start < caret) is GraphQLInlineFragment { OnEnd: >= 0, TypeCondition: null, SelectionSet: null } pending && caret >= pending.OnEnd)
            return CompositeTypes(schema, type);
        var selection = set.Selections.LastOrDefault(selection => selection.Start < caret && caret <= selection.End)
            ?? set.Selections.LastOrDefault(selection => selection.Start == caret && context.Length > 0);
        switch (selection)
        {
            case GraphQLField field:
                {
                    var definition = type is null || schema is null ? null : schema.Field(type, field.Name.Value);
                    if (field.Arguments is { } arguments && arguments.Encloses(caret)) return InArguments(context, arguments, definition?.Arguments, caret);
                    foreach (var directive in field.Directives)
                        if (directive.Arguments is { } directiveArguments && directiveArguments.Encloses(caret))
                            return InArguments(context, directiveArguments, schema?.Directive(directive.Name.Value)?.Arguments, caret);
                    if (field.SelectionSet is { } inner && inner.Encloses(caret))
                        return InSelectionSet(context, inner, schema?.Type(definition?.Type.NamedType), caret);
                    if (caret <= field.Name.End || field.Name.IsMissing) return Fields(context, type);
                    return [];
                }
            case GraphQLInlineFragment inline:
                {
                    if (inline.OnEnd >= 0 && caret >= inline.OnEnd && (inline.SelectionSet is null || caret <= inline.SelectionSet.Start)) return CompositeTypes(schema, type);
                    if (inline.SelectionSet is { } inner && inner.Encloses(caret))
                        return InSelectionSet(context, inner, inline.TypeCondition is { } condition ? schema?.Type(condition.Value) : type, caret);
                    return inline.OnEnd < 0 && inline.SelectionSet is null ? SpreadTargets(context, type) : [];
                }
            case GraphQLFragmentSpread:
                return SpreadTargets(context, type);
        }
        // Between selections: after "..." the fragments, otherwise the fields.
        if (IsAfterSpread(context)) return SpreadTargets(context, type);
        return context.Before == '$' ? [] : Fields(context, type);
    }

    private static bool IsAfterSpread(Context context)
    {
        var text = context.Document.Text;
        int at = context.Start;
        while (at > 0 && text[at - 1] is ' ' or '\t') at--;
        return at >= 3 && text[(at - 3)..at] == "...";
    }

    private static List<GraphQLCompletionItem> Fields(Context context, GraphQLNamedType? type)
    {
        if (context.Before == '$') return [];
        if (type is null || context.Schema is null) return [];
        var items = new List<GraphQLCompletionItem>(type.Fields.Count + 1);
        foreach (var field in type.Fields)
            items.Add(new(field.Name, GraphQLCompletionKind.Field, Signature(field), Describe(field.Description, field.DeprecationReason, field.IsDeprecated), IsDeprecated: field.IsDeprecated));
        if (type.IsComposite) items.Add(new("__typename", GraphQLCompletionKind.Field, "String!", "The name of the object's type."));
        return items;
    }

    /// <summary>A field as the list shows it: <c>(id: ID!): User</c>, arguments first when it has any.</summary>
    public static string Signature(GraphQLFieldDefinition field) =>
        field.Arguments.Count == 0 ? field.Type.ToString() : "(" + string.Join(", ", field.Arguments.Select(argument => argument.Name + ": " + argument.Type)) + "): " + field.Type;

    private static string Describe(string description, string? reason, bool deprecated) =>
        deprecated ? (description.Length > 0 ? description + "\n" : "") + "Deprecated: " + (reason ?? "no longer supported") : description;

    private static List<GraphQLCompletionItem> SpreadTargets(Context context, GraphQLNamedType? type)
    {
        var items = new List<GraphQLCompletionItem> { new("on", GraphQLCompletionKind.Keyword, "", "Select fields only when the object is of a given type.", "on ") };
        foreach (var fragment in context.Document.Fragments.Where(fragment => !fragment.Name.IsMissing))
        {
            var condition = fragment.TypeCondition?.Value;
            if (type is not null && context.Schema is not null && condition is not null && !CanApply(context.Schema, type, condition)) continue;
            items.Add(new(fragment.Name.Value, GraphQLCompletionKind.Fragment, condition is null ? "" : "on " + condition));
        }
        return items;
    }

    // A fragment on Condition applies within Parent when some object type can be both.
    private static bool CanApply(GraphQLSchema schema, GraphQLNamedType parent, string condition)
    {
        if (condition == parent.Name || schema.Type(condition) is not { } conditionType) return true;
        var possible = schema.PossibleTypes(parent);
        return schema.PossibleTypes(conditionType).Any(possible.Contains);
    }

    private static List<GraphQLCompletionItem> CompositeTypes(GraphQLSchema? schema, GraphQLNamedType? within)
    {
        if (schema is null) return [];
        IEnumerable<GraphQLNamedType> types = schema.Types.Where(type => type.IsComposite && !type.IsBuiltIn);
        if (within is not null && within.Kind != GraphQLTypeKind.Object) types = types.Where(type => CanApply(schema, within, type.Name));
        return types.Select(type => new GraphQLCompletionItem(type.Name, GraphQLCompletionKind.Type, type.KindLabel, type.Description)).ToList();
    }

    private static List<GraphQLCompletionItem> InputTypes(GraphQLSchema? schema) =>
        schema is null ? [] : schema.Types.Where(type => type.IsInput && !type.IsBuiltIn).Select(type => new GraphQLCompletionItem(type.Name, GraphQLCompletionKind.Type, type.KindLabel, type.Description)).ToList();

    private static List<GraphQLCompletionItem> Directives(Context context) =>
        context.Schema is null ? [] : context.Schema.Directives
            .Where(directive => directive.Locations.Count == 0 || directive.Locations.Any(location => location is "QUERY" or "MUTATION" or "SUBSCRIPTION" or "FIELD" or "FRAGMENT_DEFINITION" or "FRAGMENT_SPREAD" or "INLINE_FRAGMENT" or "VARIABLE_DEFINITION"))
            .OrderBy(directive => directive.Name, StringComparer.Ordinal)
            .Select(directive => new GraphQLCompletionItem(directive.Name, GraphQLCompletionKind.Directive, directive.Arguments.Count == 0 ? "" : "(" + string.Join(", ", directive.Arguments.Select(argument => argument.Name + ": " + argument.Type)) + ")", directive.Description))
            .ToList();

    private static List<GraphQLCompletionItem> InArguments(Context context, GraphQLArgumentList list, IReadOnlyList<GraphQLInputValue>? definitions, int caret)
    {
        var argument = list.Items.LastOrDefault(argument => argument.Start < caret || argument.Start == caret && context.Length > 0);
        if (argument is not null && argument.ColonEnd >= 0 && caret >= argument.ColonEnd && (argument.Value is null || caret <= argument.Value.End))
            return InValue(context, argument.Value, definitions?.FirstOrDefault(definition => definition.Name == argument.Name.Value)?.Type, caret);
        if (argument is not null && caret > argument.End && argument.Value is null && argument.ColonEnd >= 0)
            return InValue(context, null, definitions?.FirstOrDefault(definition => definition.Name == argument.Name.Value)?.Type, caret);
        return Names(context, list.Items, definitions, GraphQLCompletionKind.Argument);
    }

    // Argument or input field names not given yet; the one at the caret counts as not given.
    private static List<GraphQLCompletionItem> Names(Context context, List<GraphQLArgument> given, IReadOnlyList<GraphQLInputValue>? definitions, GraphQLCompletionKind kind)
    {
        if (definitions is null || context.Before == '$') return [];
        var used = given.Where(argument => !(argument.Name.Start <= context.Start + context.Length && argument.Name.End >= context.Start)).Select(argument => argument.Name.Value).ToHashSet(StringComparer.Ordinal);
        return definitions.Where(definition => !used.Contains(definition.Name))
            .OrderByDescending(definition => definition.IsRequired)
            .Select(definition => new GraphQLCompletionItem(definition.Name, kind, definition.Type + (definition.DefaultValue is null ? "" : " = " + definition.DefaultValue), Describe(definition.Description, null, definition.IsDeprecated), definition.Name + ": ", definition.IsDeprecated))
            .ToList();
    }

    private static List<GraphQLCompletionItem> InValue(Context context, GraphQLValue? value, GraphQLTypeRef? type, int caret)
    {
        var schema = context.Schema;
        switch (value)
        {
            case GraphQLObjectValue objectValue when objectValue.Encloses(caret):
                {
                    var inputType = schema?.Type(type?.NamedType);
                    var field = objectValue.Fields.LastOrDefault(field => field.Start < caret || field.Start == caret && context.Length > 0);
                    if (field is not null && field.ColonEnd >= 0 && caret >= field.ColonEnd && (field.Value is null || caret <= field.Value.End))
                        return InValue(context, field.Value, inputType?.InputField(field.Name.Value)?.Type, caret);
                    return Names(context, objectValue.Fields, inputType?.InputFields, GraphQLCompletionKind.InputField);
                }
            case GraphQLListValue listValue when listValue.Encloses(caret):
                {
                    var item = listValue.Items.LastOrDefault(item => item.Start < caret && caret <= item.End);
                    return InValue(context, item, type?.ItemType, caret);
                }
        }
        if (type is null) return context.Before == '$' ? Variables(context, null) : [];
        var named = schema?.Type(type.NamedType);
        var items = new List<GraphQLCompletionItem>();
        if (context.Before != '$')
        {
            if (named?.Kind == GraphQLTypeKind.Enum)
                items.AddRange(named.EnumValues.Select(enumValue => new GraphQLCompletionItem(enumValue.Name, GraphQLCompletionKind.EnumValue, named.Name, Describe(enumValue.Description, enumValue.DeprecationReason, enumValue.IsDeprecated), IsDeprecated: enumValue.IsDeprecated)));
            else if (type.NamedType == "Boolean")
                {
                    items.Add(new("true", GraphQLCompletionKind.Keyword, "Boolean"));
                    items.Add(new("false", GraphQLCompletionKind.Keyword, "Boolean"));
                }
        }
        items.AddRange(Variables(context, type));
        return items;
    }

    // Variables of the operation whose named type matches; after $ they are inserted without it.
    private static List<GraphQLCompletionItem> Variables(Context context, GraphQLTypeRef? type)
    {
        List<GraphQLOperation> operations = context.Operation is { } operation ? [operation] : context.Document.Operations.ToList();
        return operations.SelectMany(operation => operation.Variables)
            .Where(variable => !variable.Name.IsMissing && variable.Type is not null && (type is null || variable.Type.ToTypeRef().NamedType == type.NamedType))
            .DistinctBy(variable => variable.Name.Value)
            .Select(variable => new GraphQLCompletionItem(context.Before == '$' ? variable.Name.Value : "$" + variable.Name.Value, GraphQLCompletionKind.Variable, variable.Type!.ToTypeRef().ToString()))
            .ToList();
    }

    // A small scan from the start of the line: enough to tell a comment or a one-line string, which is all a query has.
    private static bool InCommentOrString(string text, int offset)
    {
        int lineStart = offset;
        while (lineStart > 0 && text[lineStart - 1] is not ('\n' or '\r')) lineStart--;
        bool inString = false;
        for (int i = lineStart; i < offset; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (c == '\\') i++; else if (c == '"') inString = false;
            }
            else if (c == '"') inString = true;
            else if (c == '#') return true;
        }
        return inString;
    }
}
