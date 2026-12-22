namespace WpfStudio.Api.GraphQL;

/// <summary>
/// Reads a schema written in the schema definition language (a <c>schema.graphql</c> file): types, interfaces, unions,
/// enums, inputs, scalars, directives, <c>schema { … }</c> and <c>extend</c>. Parts it cannot read are skipped, so one
/// unusual line does not lose the rest; it fails only when nothing usable is found.
/// </summary>
internal sealed class GraphQLSdlReader
{
    private readonly string _text;
    private readonly List<GraphQLToken> _tokens;
    private readonly Dictionary<string, TypeBuilder> _types = new(StringComparer.Ordinal);
    private readonly List<GraphQLDirectiveDefinition> _directives = [];
    private readonly List<string> _problems = [];
    private string? _query, _mutation, _subscription;
    private int _index;

    private GraphQLSdlReader(string text)
    {
        _text = text;
        _tokens = GraphQLLexer.Tokenize(text);
    }

    public static GraphQLSchema Read(string text) => new GraphQLSdlReader(text).ReadSchema();

    private GraphQLToken Current => _tokens[_index];
    private bool AtEnd => Current.Kind == GraphQLTokenKind.End;

    private GraphQLToken Advance()
    {
        var token = Current;
        if (!AtEnd) _index++;
        return token;
    }

    private bool Accept(string punctuator)
    {
        if (!Current.Is(punctuator)) return false;
        Advance();
        return true;
    }

    private GraphQLSchema ReadSchema()
    {
        while (!AtEnd)
        {
            var before = _index;
            try
            {
                ReadDefinition();
            }
            catch (FormatException exception)
            {
                _problems.Add(exception.Message);
                SkipToNextDefinition();
            }
            if (_index == before) Advance();
        }
        var types = _types.Values.Select(builder => builder.Build()).ToList();
        if (types.Count == 0)
            throw new GraphQLSchemaException(_problems.Count > 0 ? "The schema could not be read: " + _problems[0] : "The file defines no types. Choose a schema written in GraphQL's schema language, or an introspection result (.json).");
        return new GraphQLSchema(types, _query, _mutation, _subscription, _directives);
    }

    private static readonly HashSet<string> DefinitionKeywords = new(StringComparer.Ordinal) { "type", "interface", "union", "enum", "input", "scalar", "directive", "schema", "extend" };

    private void SkipToNextDefinition()
    {
        int depth = 0;
        while (!AtEnd)
        {
            if (Current.Is("{")) depth++;
            else if (Current.Is("}"))
            {
                depth = Math.Max(0, depth - 1);
                Advance();
                if (depth == 0) return;
                continue;
            }
            else if (depth == 0 && Current.Kind == GraphQLTokenKind.Name && DefinitionKeywords.Contains(Current.Text)) return;
            Advance();
        }
    }

    private FormatException Problem(string message)
    {
        var (line, column) = LineColumn(_text, Current.Start);
        return new FormatException($"{message} (line {line}, column {column}).");
    }

    internal static (int Line, int Column) LineColumn(string text, int offset)
    {
        int line = 1, start = 0;
        for (int i = 0; i < Math.Min(offset, text.Length); i++)
            if (text[i] == '\n')
            {
                line++;
                start = i + 1;
            }
        return (line, offset - start + 1);
    }

    private string Name(string what)
    {
        if (Current.Kind != GraphQLTokenKind.Name) throw Problem("Expected " + what);
        return Advance().Text;
    }

    private string? Description() => Current.Kind is GraphQLTokenKind.String or GraphQLTokenKind.BlockString ? GraphQLLexer.StringValue(Advance()) : null;

    private void ReadDefinition()
    {
        var description = Description() ?? "";
        var extend = Current.IsName("extend");
        if (extend) Advance();
        var keyword = Name("a definition such as type, input or enum");
        switch (keyword)
        {
            case "schema":
                SkipDirectives();
                if (!Accept("{")) throw Problem("Expected { after schema");
                while (!AtEnd && !Current.Is("}"))
                {
                    var operation = Name("query, mutation or subscription");
                    if (!Accept(":")) throw Problem("Expected :");
                    var type = Name("a type name");
                    if (operation == "query") _query = type; else if (operation == "mutation") _mutation = type; else if (operation == "subscription") _subscription = type;
                }
                Accept("}");
                break;
            case "scalar":
                Builder(Name("the scalar's name"), GraphQLTypeKind.Scalar, description, extend);
                SkipDirectives();
                break;
            case "type" or "interface":
                {
                    var builder = Builder(Name("the type's name"), keyword == "type" ? GraphQLTypeKind.Object : GraphQLTypeKind.Interface, description, extend);
                    if (Current.IsName("implements"))
                    {
                        Advance();
                        Accept("&");
                        while (Current.Kind == GraphQLTokenKind.Name && !Current.Is("{") && !DefinitionKeywords.Contains(Current.Text) || Current.Is("&"))
                        {
                            if (Accept("&")) continue;
                            builder.Interfaces.Add(Advance().Text);
                        }
                    }
                    SkipDirectives();
                    if (Accept("{"))
                    {
                        while (!AtEnd && !Current.Is("}")) builder.Fields.Add(ReadField());
                        Accept("}");
                    }
                    break;
                }
            case "union":
                {
                    var builder = Builder(Name("the union's name"), GraphQLTypeKind.Union, description, extend);
                    SkipDirectives();
                    if (Accept("="))
                    {
                        Accept("|");
                        do builder.PossibleTypes.Add(Name("a member type")); while (Accept("|"));
                    }
                    break;
                }
            case "enum":
                {
                    var builder = Builder(Name("the enum's name"), GraphQLTypeKind.Enum, description, extend);
                    SkipDirectives();
                    if (Accept("{"))
                    {
                        while (!AtEnd && !Current.Is("}"))
                        {
                            var valueDescription = Description() ?? "";
                            var value = Name("an enum value");
                            var (deprecated, reason) = ReadDeprecation();
                            builder.EnumValues.Add(new GraphQLEnumValue { Name = value, Description = valueDescription, IsDeprecated = deprecated, DeprecationReason = reason });
                        }
                        Accept("}");
                    }
                    break;
                }
            case "input":
                {
                    var builder = Builder(Name("the input's name"), GraphQLTypeKind.InputObject, description, extend);
                    SkipDirectives();
                    if (Accept("{"))
                    {
                        while (!AtEnd && !Current.Is("}")) builder.InputFields.Add(ReadInputValue());
                        Accept("}");
                    }
                    break;
                }
            case "directive":
                {
                    if (!Accept("@")) throw Problem("Expected @ and the directive's name");
                    var name = Name("the directive's name");
                    var arguments = Current.Is("(") ? ReadArguments() : [];
                    if (Current.IsName("repeatable")) Advance();
                    if (!Current.IsName("on")) throw Problem("Expected on and where the directive can be used");
                    Advance();
                    Accept("|");
                    var locations = new List<string>();
                    do locations.Add(Name("a location")); while (Accept("|"));
                    _directives.Add(new GraphQLDirectiveDefinition { Name = name, Description = description, Arguments = arguments, Locations = locations });
                    break;
                }
            default:
                throw Problem($"'{keyword}' does not start a definition");
        }
    }

    private GraphQLFieldDefinition ReadField()
    {
        var description = Description() ?? "";
        var name = Name("a field's name");
        var arguments = Current.Is("(") ? ReadArguments() : [];
        if (!Accept(":")) throw Problem($"Expected : and the type of {name}");
        var type = ReadType();
        var (deprecated, reason) = ReadDeprecation();
        return new GraphQLFieldDefinition { Name = name, Description = description, Arguments = arguments, Type = type, IsDeprecated = deprecated, DeprecationReason = reason };
    }

    private List<GraphQLInputValue> ReadArguments()
    {
        Advance();
        var arguments = new List<GraphQLInputValue>();
        while (!AtEnd && !Current.Is(")")) arguments.Add(ReadInputValue());
        if (!Accept(")")) throw Problem("Expected )");
        return arguments;
    }

    private GraphQLInputValue ReadInputValue()
    {
        var description = Description() ?? "";
        var name = Name("an argument's name");
        if (!Accept(":")) throw Problem($"Expected : and the type of {name}");
        var type = ReadType();
        string? defaultValue = null;
        if (Accept("=")) defaultValue = ReadValueText();
        var (deprecated, _) = ReadDeprecation();
        return new GraphQLInputValue { Name = name, Description = description, Type = type, DefaultValue = defaultValue, IsDeprecated = deprecated };
    }

    private GraphQLTypeRef ReadType()
    {
        GraphQLTypeRef type;
        if (Accept("["))
        {
            type = GraphQLTypeRef.ListOf(ReadType());
            if (!Accept("]")) throw Problem("Expected ]");
        }
        else type = GraphQLTypeRef.Named(Name("a type"));
        return Accept("!") ? GraphQLTypeRef.NonNullOf(type) : type;
    }

    // A default value as written, from its first token to its last, brackets balanced.
    private string ReadValueText()
    {
        var start = Current.Start;
        int depth = 0, end = start;
        do
        {
            if (AtEnd) break;
            if (Current.Is("[") || Current.Is("{")) depth++;
            else if (Current.Is("]") || Current.Is("}")) depth--;
            end = Advance().End;
        }
        while (depth > 0);
        return _text[start..end];
    }

    private (bool Deprecated, string? Reason) ReadDeprecation()
    {
        bool deprecated = false;
        string? reason = null;
        while (Current.Is("@"))
        {
            Advance();
            var name = Name("a directive's name");
            if (name == "deprecated")
            {
                deprecated = true;
                reason = "No longer supported";
            }
            if (!Current.Is("(")) continue;
            Advance();
            while (!AtEnd && !Current.Is(")"))
            {
                var argument = Name("an argument's name");
                if (!Accept(":")) throw Problem("Expected :");
                var value = Current;
                var text = ReadValueText();
                if (name == "deprecated" && argument == "reason") reason = value.Kind is GraphQLTokenKind.String or GraphQLTokenKind.BlockString ? GraphQLLexer.StringValue(value) : text;
            }
            Accept(")");
        }
        return (deprecated, reason);
    }

    private void SkipDirectives() => ReadDeprecation();

    private TypeBuilder Builder(string name, GraphQLTypeKind kind, string description, bool extend)
    {
        if (_types.TryGetValue(name, out var existing))
        {
            if (!extend && existing.Description.Length == 0) existing.Description = description;
            return existing;
        }
        return _types[name] = new TypeBuilder(name, kind) { Description = description };
    }

    private sealed class TypeBuilder(string name, GraphQLTypeKind kind)
    {
        public string Description { get; set; } = "";
        public List<GraphQLFieldDefinition> Fields { get; } = [];
        public List<GraphQLInputValue> InputFields { get; } = [];
        public List<GraphQLEnumValue> EnumValues { get; } = [];
        public List<string> Interfaces { get; } = [];
        public List<string> PossibleTypes { get; } = [];

        public GraphQLNamedType Build() => new()
        {
            Name = name, Kind = kind, Description = Description, Fields = Fields, InputFields = InputFields, EnumValues = EnumValues, Interfaces = Interfaces, PossibleTypes = PossibleTypes,
        };
    }
}
