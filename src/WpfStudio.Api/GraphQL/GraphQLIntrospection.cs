using System.Text.Json;

namespace WpfStudio.Api.GraphQL;

/// <summary>The standard introspection query, and reading its answer into a <see cref="GraphQLSchema"/>.</summary>
public static class GraphQLIntrospection
{
    public const string OperationName = "IntrospectionQuery";

    /// <summary>The query GraphiQL and most clients send; seven levels of wrappers cover <c>[[Int!]!]!</c> and more.</summary>
    public const string Query = """
        query IntrospectionQuery {
          __schema {
            queryType { name }
            mutationType { name }
            subscriptionType { name }
            types { ...FullType }
            directives {
              name
              description
              locations
              args { ...InputValue }
            }
          }
        }

        fragment FullType on __Type {
          kind
          name
          description
          fields(includeDeprecated: true) {
            name
            description
            args { ...InputValue }
            type { ...TypeRef }
            isDeprecated
            deprecationReason
          }
          inputFields { ...InputValue }
          interfaces { ...TypeRef }
          enumValues(includeDeprecated: true) {
            name
            description
            isDeprecated
            deprecationReason
          }
          possibleTypes { ...TypeRef }
        }

        fragment InputValue on __InputValue {
          name
          description
          type { ...TypeRef }
          defaultValue
        }

        fragment TypeRef on __Type {
          kind
          name
          ofType { kind name ofType { kind name ofType { kind name ofType { kind name ofType { kind name ofType { kind name ofType { kind name } } } } } } }
        }
        """;

    /// <summary>
    /// Reads a server's answer to <see cref="Query"/>. Throws <see cref="GraphQLSchemaException"/> with a message for the
    /// person when the answer holds no schema: introspection turned off, sign-in needed, or not a GraphQL endpoint.
    /// </summary>
    public static GraphQLSchema ReadResponse(int statusCode, string body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 256 });
        }
        catch (JsonException)
        {
            throw new GraphQLSchemaException(statusCode is 401 or 403
                ? $"The server wants credentials ({statusCode}). Set them under Auth or Headers, then fetch the schema again."
                : $"The server did not answer with JSON (status {statusCode}). Check that the address is the GraphQL endpoint, such as https://example.com/graphql.");
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && Schema(root) is { } schema) return Read(schema);
            var message = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array
                ? string.Join(" ", errors.EnumerateArray().Select(error => error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null).Where(text => !string.IsNullOrWhiteSpace(text)).Take(3))
                : "";
            if (statusCode is 401 or 403)
                throw new GraphQLSchemaException($"The server wants credentials ({statusCode}){(message.Length > 0 ? ": " + message : "")}. Set them under Auth or Headers, then fetch the schema again.");
            if (message.Length > 0)
                throw new GraphQLSchemaException($"The server did not return its schema: {message} Introspection is often turned off on production servers: ask for the schema file (.graphql) and load it with Load schema file.");
            throw new GraphQLSchemaException($"The answer (status {statusCode}) holds no schema. Check that the address is the GraphQL endpoint and that the server allows introspection, or load the schema file (.graphql) instead.");
        }
    }

    internal static GraphQLSchema ReadSchema(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 256 });
            return document.RootElement.ValueKind == JsonValueKind.Object && Schema(document.RootElement) is { } schema
                ? Read(schema)
                : throw new GraphQLSchemaException("This JSON is not an introspection result: it has no __schema.");
        }
        catch (JsonException exception)
        {
            throw new GraphQLSchemaException("The schema is not valid JSON: " + exception.Message, exception);
        }
    }

    // {"data":{"__schema":…}}, {"__schema":…} or the __schema object itself.
    private static JsonElement? Schema(JsonElement root)
    {
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("__schema", out var inData) && inData.ValueKind == JsonValueKind.Object) return inData;
        if (root.TryGetProperty("__schema", out var schema) && schema.ValueKind == JsonValueKind.Object) return schema;
        return root.TryGetProperty("types", out var types) && types.ValueKind == JsonValueKind.Array ? root : null;
    }

    private static GraphQLSchema Read(JsonElement schema)
    {
        var types = new List<GraphQLNamedType>();
        if (schema.TryGetProperty("types", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var type in list.EnumerateArray())
                if (type.ValueKind == JsonValueKind.Object && Text(type, "name") is { Length: > 0 } name) types.Add(ReadType(type, name));
        if (types.Count == 0) throw new GraphQLSchemaException("The schema lists no types.");
        var directives = new List<GraphQLDirectiveDefinition>();
        if (schema.TryGetProperty("directives", out var directiveList) && directiveList.ValueKind == JsonValueKind.Array)
            foreach (var directive in directiveList.EnumerateArray())
                if (directive.ValueKind == JsonValueKind.Object && Text(directive, "name") is { Length: > 0 } name)
                    directives.Add(new GraphQLDirectiveDefinition
                    {
                        Name = name, Description = Text(directive, "description") ?? "", Arguments = InputValues(directive, "args"),
                        Locations = Array(directive, "locations").Where(location => location.ValueKind == JsonValueKind.String).Select(location => location.GetString()!).ToList(),
                    });
        return new GraphQLSchema(types, RootName(schema, "queryType"), RootName(schema, "mutationType"), RootName(schema, "subscriptionType"), directives);
    }

    private static string? RootName(JsonElement schema, string property) =>
        schema.TryGetProperty(property, out var root) && root.ValueKind == JsonValueKind.Object ? Text(root, "name") : null;

    private static GraphQLNamedType ReadType(JsonElement type, string name) => new()
    {
        Name = name,
        Kind = Text(type, "kind") switch
        {
            "OBJECT" => GraphQLTypeKind.Object, "INTERFACE" => GraphQLTypeKind.Interface, "UNION" => GraphQLTypeKind.Union,
            "ENUM" => GraphQLTypeKind.Enum, "INPUT_OBJECT" => GraphQLTypeKind.InputObject, _ => GraphQLTypeKind.Scalar,
        },
        Description = Text(type, "description") ?? "",
        Fields = Array(type, "fields").Where(field => field.ValueKind == JsonValueKind.Object && Text(field, "name") is { Length: > 0 }).Select(field => new GraphQLFieldDefinition
        {
            Name = Text(field, "name")!,
            Description = Text(field, "description") ?? "",
            Arguments = InputValues(field, "args"),
            Type = TypeRef(field, "type"),
            IsDeprecated = Flag(field, "isDeprecated"),
            DeprecationReason = Text(field, "deprecationReason"),
        }).ToList(),
        InputFields = InputValues(type, "inputFields"),
        EnumValues = Array(type, "enumValues").Where(value => value.ValueKind == JsonValueKind.Object && Text(value, "name") is { Length: > 0 }).Select(value => new GraphQLEnumValue
        {
            Name = Text(value, "name")!, Description = Text(value, "description") ?? "", IsDeprecated = Flag(value, "isDeprecated"), DeprecationReason = Text(value, "deprecationReason"),
        }).ToList(),
        Interfaces = Array(type, "interfaces").Select(reference => reference.ValueKind == JsonValueKind.Object ? Text(reference, "name") : null).OfType<string>().ToList(),
        PossibleTypes = Array(type, "possibleTypes").Select(reference => reference.ValueKind == JsonValueKind.Object ? Text(reference, "name") : null).OfType<string>().ToList(),
    };

    private static List<GraphQLInputValue> InputValues(JsonElement owner, string property) =>
        Array(owner, property).Where(value => value.ValueKind == JsonValueKind.Object && Text(value, "name") is { Length: > 0 }).Select(value => new GraphQLInputValue
        {
            Name = Text(value, "name")!, Description = Text(value, "description") ?? "", Type = TypeRef(value, "type"), DefaultValue = Text(value, "defaultValue"),
            IsDeprecated = Flag(value, "isDeprecated"),
        }).ToList();

    private static GraphQLTypeRef TypeRef(JsonElement owner, string property)
    {
        if (!owner.TryGetProperty(property, out var reference) || reference.ValueKind != JsonValueKind.Object) return GraphQLTypeRef.Named("String");
        var inner = reference.TryGetProperty("ofType", out var ofType) && ofType.ValueKind == JsonValueKind.Object ? (JsonElement?)ofType : null;
        return Text(reference, "kind") switch
        {
            "NON_NULL" when inner is not null => GraphQLTypeRef.NonNullOf(TypeRef(reference, "ofType")),
            "LIST" when inner is not null => GraphQLTypeRef.ListOf(TypeRef(reference, "ofType")),
            _ => GraphQLTypeRef.Named(Text(reference, "name") ?? "String"),
        };
    }

    private static IEnumerable<JsonElement> Array(JsonElement owner, string property) =>
        owner.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static string? Text(JsonElement owner, string property) =>
        owner.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Flag(JsonElement owner, string property) => owner.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;
}
