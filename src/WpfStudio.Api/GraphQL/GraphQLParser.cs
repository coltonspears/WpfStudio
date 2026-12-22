namespace WpfStudio.Api.GraphQL;

/// <summary>
/// Reads a query document (operations and fragments) the way an editor needs it: every problem is recorded and the
/// parser carries on, so a half-typed query still gives the structure around the caret.
/// </summary>
internal sealed class GraphQLParser
{
    private readonly string _text;
    private readonly List<GraphQLToken> _tokens;
    private readonly List<GraphQLDiagnostic> _errors = [];
    private int _index;

    public GraphQLParser(string text)
    {
        _text = text;
        _tokens = GraphQLLexer.Tokenize(text, keepComments: false, _errors);
    }

    private GraphQLToken Current => _tokens[_index];
    private GraphQLToken Previous => _tokens[Math.Max(0, _index - 1)];
    private bool AtEnd => Current.Kind == GraphQLTokenKind.End;

    private GraphQLToken Advance()
    {
        var token = Current;
        if (!AtEnd) _index++;
        return token;
    }

    // Where a node left open stops: past the last token read, or the end of the text when the text ran out.
    private int StopOffset => AtEnd ? _text.Length : Previous.End;

    private void Error(string message, GraphQLToken at) =>
        _errors.Add(new(message + (at.Kind == GraphQLTokenKind.End ? "" : $" Found '{Shorten(at.Text)}'."), at.Kind == GraphQLTokenKind.End ? _text.Length : at.Start, at.Length));

    private static string Shorten(string text) => text.Length > 24 ? text[..24] + "…" : text;

    public GraphQLDocument ParseDocument()
    {
        var document = new GraphQLDocument { Text = _text };
        while (!AtEnd)
        {
            var token = Current;
            if (token.Is("{") || token.IsName("query") || token.IsName("mutation") || token.IsName("subscription")) document.Definitions.Add(ParseOperation());
            else if (token.IsName("fragment")) document.Definitions.Add(ParseFragment());
            else
            {
                Error("Expected query, mutation, subscription, fragment or {.", token);
                Advance();
            }
        }
        document.Errors.AddRange(_errors.OrderBy(error => error.Start));
        return document;
    }

    private GraphQLOperation ParseOperation()
    {
        var operation = new GraphQLOperation { Start = Current.Start };
        if (Current.Is("{"))
        {
            operation.IsShorthand = true;
            operation.KeywordEnd = Current.Start;
        }
        else
        {
            var keyword = Advance();
            operation.Kind = keyword.Text switch { "mutation" => GraphQLOperationKind.Mutation, "subscription" => GraphQLOperationKind.Subscription, _ => GraphQLOperationKind.Query };
            operation.KeywordEnd = keyword.End;
            if (Current.Kind == GraphQLTokenKind.Name) operation.Name = NameFrom(Advance());
            if (Current.Is("(")) operation.VariableList = ParseVariableDefinitions(operation.Variables);
            ParseDirectives(operation.Directives);
        }
        if (Current.Is("{")) operation.SelectionSet = ParseSelectionSet();
        else Error("Expected { and the fields to select.", Current);
        operation.End = operation.SelectionSet?.End ?? StopOffset;
        return operation;
    }

    private GraphQLFragment ParseFragment()
    {
        var fragment = new GraphQLFragment { Start = Advance().Start };
        if (Current.Kind == GraphQLTokenKind.Name && !Current.IsName("on")) fragment.Name = NameFrom(Advance());
        else
        {
            fragment.Name = Missing();
            Error("Expected the fragment's name.", Current);
        }
        if (Current.IsName("on"))
        {
            fragment.OnEnd = Advance().End;
            if (Current.Kind == GraphQLTokenKind.Name) fragment.TypeCondition = NameFrom(Advance());
            else Error("Expected the type the fragment applies to.", Current);
        }
        else Error("Expected on and a type, as in fragment Name on Type.", Current);
        ParseDirectives(fragment.Directives);
        if (Current.Is("{")) fragment.SelectionSet = ParseSelectionSet();
        else Error("Expected { and the fields to select.", Current);
        fragment.End = fragment.SelectionSet?.End ?? StopOffset;
        return fragment;
    }

    private GraphQLSelectionSet ParseSelectionSet()
    {
        var set = new GraphQLSelectionSet { Start = Advance().Start };
        while (!AtEnd && !Current.Is("}"))
        {
            var before = _index;
            if (Current.Is("...")) set.Selections.Add(ParseFragmentSelection());
            else if (Current.Kind == GraphQLTokenKind.Name) set.Selections.Add(ParseField());
            else
            {
                Error(set.Selections.Count == 0 ? "Expected a field to select." : "Expected a field or }.", Current);
                // A stray ) or ] is skipped; anything else too, but always one token at a time so the loop ends.
                Advance();
            }
            if (_index == before) Advance();
        }
        if (Current.Is("}"))
        {
            set.IsClosed = true;
            set.End = Advance().End;
            if (set.Selections.Count == 0) _errors.Add(new("Select at least one field between the braces.", set.Start, set.End - set.Start));
        }
        else
        {
            set.End = _text.Length;
            _errors.Add(new("This { is not closed.", set.Start, 1));
        }
        return set;
    }

    private GraphQLField ParseField()
    {
        var field = new GraphQLField { Start = Current.Start };
        var first = NameFrom(Advance());
        if (Current.Is(":"))
        {
            var colon = Advance();
            field.Alias = first;
            if (Current.Kind == GraphQLTokenKind.Name) field.Name = NameFrom(Advance());
            else
            {
                field.Name = new GraphQLName { Start = colon.End, End = colon.End };
                Error("Expected the field's name after the alias.", Current);
            }
        }
        else field.Name = first;
        if (Current.Is("(")) field.Arguments = ParseArguments();
        ParseDirectives(field.Directives);
        if (Current.Is("{")) field.SelectionSet = ParseSelectionSet();
        field.End = StopOffsetOf(field.SelectionSet) ?? StopOffsetOfDirectives(field.Directives) ?? field.Arguments?.End ?? field.Name.End;
        return field;
    }

    private static int? StopOffsetOf(GraphQLNode? node) => node?.End;
    private static int? StopOffsetOfDirectives(List<GraphQLDirective> directives) => directives.Count == 0 ? null : directives[^1].End;

    private GraphQLSelection ParseFragmentSelection()
    {
        var spread = Advance();
        if (Current.Kind == GraphQLTokenKind.Name && !Current.IsName("on"))
        {
            var named = new GraphQLFragmentSpread { Start = spread.Start, Name = NameFrom(Advance()) };
            ParseDirectives(named.Directives);
            named.End = StopOffsetOfDirectives(named.Directives) ?? named.Name.End;
            return named;
        }
        var inline = new GraphQLInlineFragment { Start = spread.Start };
        if (Current.IsName("on"))
        {
            inline.OnEnd = Advance().End;
            if (Current.Kind == GraphQLTokenKind.Name) inline.TypeCondition = NameFrom(Advance());
            else Error("Expected a type after on.", Current);
        }
        ParseDirectives(inline.Directives);
        if (Current.Is("{")) inline.SelectionSet = ParseSelectionSet();
        else if (inline.OnEnd < 0 && inline.Directives.Count == 0) Error("Expected a fragment's name, or on and a type.", Current);
        else Error("Expected { and the fields to select.", Current);
        inline.End = inline.SelectionSet?.End ?? StopOffsetOfDirectives(inline.Directives) ?? inline.TypeCondition?.End ?? (inline.OnEnd >= 0 ? inline.OnEnd : spread.End);
        return inline;
    }

    private GraphQLArgumentList ParseArguments()
    {
        var list = new GraphQLArgumentList { Start = Advance().Start };
        while (!AtEnd && !Current.Is(")"))
        {
            if (Current.Kind == GraphQLTokenKind.Name) list.Items.Add(ParseArgument(constant: false));
            else if (Current.Is("{") || Current.Is("}")) break;
            else
            {
                Error("Expected an argument's name or ).", Current);
                Advance();
            }
        }
        if (Current.Is(")"))
        {
            list.IsClosed = true;
            list.End = Advance().End;
        }
        else
        {
            list.End = AtEnd ? _text.Length : Current.Start;
            _errors.Add(new("This ( is not closed.", list.Start, 1));
        }
        if (list.IsClosed && list.Items.Count == 0) _errors.Add(new("Give at least one argument, or remove the parentheses.", list.Start, list.End - list.Start));
        return list;
    }

    private GraphQLArgument ParseArgument(bool constant)
    {
        var argument = new GraphQLArgument { Start = Current.Start, Name = NameFrom(Advance()) };
        if (Current.Is(":"))
        {
            argument.ColonEnd = Advance().End;
            if (StartsValue(Current)) argument.Value = ParseValue(constant);
            else Error("Expected a value.", Current);
        }
        else Error($"Expected : and a value for {argument.Name.Value}.", Current);
        argument.End = argument.Value?.End ?? (argument.ColonEnd >= 0 ? argument.ColonEnd : argument.Name.End);
        return argument;
    }

    private static bool StartsValue(GraphQLToken token) =>
        token.Kind is GraphQLTokenKind.Int or GraphQLTokenKind.Float or GraphQLTokenKind.String or GraphQLTokenKind.BlockString or GraphQLTokenKind.Name
        || token.Is("$") || token.Is("[") || token.Is("{");

    private GraphQLValue ParseValue(bool constant)
    {
        var token = Current;
        switch (token.Kind)
        {
            case GraphQLTokenKind.Int:
                Advance();
                return Scalar(GraphQLScalarKind.Int, token);
            case GraphQLTokenKind.Float:
                Advance();
                return Scalar(GraphQLScalarKind.Float, token);
            case GraphQLTokenKind.String or GraphQLTokenKind.BlockString:
                Advance();
                return Scalar(GraphQLScalarKind.String, token);
            case GraphQLTokenKind.Name:
                Advance();
                return Scalar(token.Text switch { "true" or "false" => GraphQLScalarKind.Boolean, "null" => GraphQLScalarKind.Null, _ => GraphQLScalarKind.Enum }, token);
        }
        if (token.Is("$"))
        {
            Advance();
            var variable = new GraphQLVariableValue { Start = token.Start };
            if (Current.Kind == GraphQLTokenKind.Name && Current.Start == token.End) variable.Name = NameFrom(Advance());
            else
            {
                variable.Name = new GraphQLName { Start = token.End, End = token.End };
                Error("Expected a variable's name after $.", Current);
            }
            if (constant) _errors.Add(new("A variable cannot be used here: a default value must be written out.", token.Start, variable.Name.End - token.Start));
            variable.End = variable.Name.End;
            return variable;
        }
        if (token.Is("["))
        {
            var list = new GraphQLListValue { Start = Advance().Start };
            while (!AtEnd && !Current.Is("]") && StartsValue(Current)) list.Items.Add(ParseValue(constant));
            if (Current.Is("]"))
            {
                list.IsClosed = true;
                list.End = Advance().End;
            }
            else
            {
                list.End = AtEnd ? _text.Length : Current.Start;
                _errors.Add(new("This [ is not closed.", list.Start, 1));
            }
            return list;
        }
        var value = new GraphQLObjectValue { Start = Advance().Start };
        while (!AtEnd && Current.Kind == GraphQLTokenKind.Name) value.Fields.Add(ParseArgument(constant));
        if (Current.Is("}"))
        {
            value.IsClosed = true;
            value.End = Advance().End;
        }
        else
        {
            value.End = AtEnd ? _text.Length : Current.Start;
            _errors.Add(new("This { is not closed.", value.Start, 1));
        }
        return value;
    }

    private static GraphQLScalarValue Scalar(GraphQLScalarKind kind, GraphQLToken token) => new() { Kind = kind, Text = token.Text, Start = token.Start, End = token.End };

    private GraphQLNode ParseVariableDefinitions(List<GraphQLVariableDefinition> variables)
    {
        var list = new GraphQLArgumentList { Start = Advance().Start };
        while (!AtEnd && !Current.Is(")") && !Current.Is("{"))
        {
            if (!Current.Is("$"))
            {
                Error("Expected a variable such as $id.", Current);
                Advance();
                continue;
            }
            var dollar = Advance();
            var definition = new GraphQLVariableDefinition { Start = dollar.Start };
            if (Current.Kind == GraphQLTokenKind.Name && Current.Start == dollar.End) definition.Name = NameFrom(Advance());
            else
            {
                definition.Name = new GraphQLName { Start = dollar.End, End = dollar.End };
                Error("Expected a variable's name after $.", Current);
            }
            if (Current.Is(":"))
            {
                definition.ColonEnd = Advance().End;
                if (Current.Kind == GraphQLTokenKind.Name || Current.Is("[")) definition.Type = ParseType();
                else Error("Expected the variable's type, such as ID!.", Current);
            }
            else Error("Expected : and the variable's type.", Current);
            if (Current.Is("="))
            {
                Advance();
                if (StartsValue(Current)) definition.DefaultValue = ParseValue(constant: true);
                else Error("Expected a default value.", Current);
            }
            ParseDirectives(definition.Directives);
            definition.End = StopOffsetOfDirectives(definition.Directives) ?? definition.DefaultValue?.End ?? definition.Type?.End ?? (definition.ColonEnd >= 0 ? definition.ColonEnd : definition.Name.End);
            variables.Add(definition);
        }
        if (Current.Is(")"))
        {
            list.IsClosed = true;
            list.End = Advance().End;
        }
        else
        {
            list.End = AtEnd ? _text.Length : Current.Start;
            _errors.Add(new("This ( is not closed.", list.Start, 1));
        }
        return list;
    }

    private GraphQLTypeNode ParseType()
    {
        GraphQLTypeNode type;
        if (Current.Is("["))
        {
            var list = new GraphQLListTypeNode { Start = Advance().Start };
            if (Current.Kind == GraphQLTokenKind.Name || Current.Is("[")) list.OfType = ParseType();
            else Error("Expected the type of the list's items.", Current);
            if (Current.Is("]")) list.End = Advance().End;
            else
            {
                list.End = StopOffset;
                Error("Expected ] to close the list type.", Current);
            }
            type = list;
        }
        else
        {
            var name = NameFrom(Advance());
            type = new GraphQLNamedTypeNode { Name = name, Start = name.Start, End = name.End };
        }
        if (Current.Is("!")) type = new GraphQLNonNullTypeNode { OfType = type, Start = type.Start, End = Advance().End };
        return type;
    }

    private void ParseDirectives(List<GraphQLDirective> directives)
    {
        while (Current.Is("@"))
        {
            var at = Advance();
            var directive = new GraphQLDirective { Start = at.Start };
            if (Current.Kind == GraphQLTokenKind.Name && Current.Start == at.End) directive.Name = NameFrom(Advance());
            else
            {
                directive.Name = new GraphQLName { Start = at.End, End = at.End };
                Error("Expected a directive's name after @.", Current);
            }
            if (Current.Is("(")) directive.Arguments = ParseArguments();
            directive.End = directive.Arguments?.End ?? directive.Name.End;
            directives.Add(directive);
        }
    }

    private static GraphQLName NameFrom(GraphQLToken token) => new() { Value = token.Kind == GraphQLTokenKind.Name ? token.Text : "", Start = token.Start, End = token.End };
    private GraphQLName Missing() => new() { Start = Current.Start, End = Current.Start };
}
