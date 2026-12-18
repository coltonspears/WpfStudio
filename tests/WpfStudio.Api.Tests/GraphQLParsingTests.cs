using WpfStudio.Api.GraphQL;
using static WpfStudio.Api.Tests.GraphQLTestSchema;

namespace WpfStudio.Api.Tests;

public sealed class GraphQLParsingTests
{
    [Fact]
    public void TheLexerReadsEveryKindOfTokenAndSkipsCommasAndComments()
    {
        var tokens = GraphQLLexer.Tokenize("""query($a: [Int!]! = -1.5e3, $b: String = "x\"y") @dir # note""" + "\n" + "{ ...F ... on T { \"\"\"block\"\"\" } }");
        Assert.Equal(
            ["query", "(", "$", "a", ":", "[", "Int", "!", "]", "!", "=", "-1.5e3", "$", "b", ":", "String", "=", "\"x\\\"y\"", ")", "@", "dir", "{", "...", "F", "...", "on", "T", "{", "\"\"\"block\"\"\"", "}", "}", ""],
            tokens.Select(token => token.Text));
        Assert.Equal(GraphQLTokenKind.Float, tokens[11].Kind);
        Assert.Equal(GraphQLTokenKind.BlockString, tokens[28].Kind);
        Assert.Equal(GraphQLTokenKind.End, tokens[^1].Kind);
        Assert.Contains(GraphQLLexer.Tokenize("a # c", keepComments: true), token => token.Kind == GraphQLTokenKind.Comment && token.Text == "# c");
    }

    [Fact]
    public void TheLexerReportsUnfinishedStringsAndStrayCharactersWithoutStopping()
    {
        var errors = new List<GraphQLDiagnostic>();
        var tokens = GraphQLLexer.Tokenize("{ a(x: \"open\n b) ; c .. d }", errors: errors);
        Assert.Contains(errors, error => error.Message.Contains("not closed", StringComparison.Ordinal) && error.Start == 7);
        Assert.Contains(errors, error => error.Message.Contains("';'", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Message.Contains("three dots", StringComparison.Ordinal));
        Assert.Contains(tokens, token => token.IsName("d"));
    }

    [Fact]
    public void StringValuesReadEscapesAndBlockStringIndentation()
    {
        Assert.Equal("a\"b\nc\u00e9", GraphQLLexer.StringValue(GraphQLLexer.Tokenize("\"a\\\"b\\nc\\u00e9\"")[0]));
        Assert.Equal("first\n  indented\nlast", GraphQLLexer.StringValue(GraphQLLexer.Tokenize("\"\"\"\n    first\n      indented\n    last\n  \"\"\"")[0]));
    }

    [Fact]
    public void ADocumentWithOperationsFragmentsAliasesVariablesAndDirectivesParses()
    {
        var text = N("""
            query Users($first: Int = 5, $role: Role!) @cached(ttl: 1) {
              everyone: users(first: $first, role: $role, filter: { name: "a", nested: { role: ADMIN } }) {
                ...UserParts
                ... on User @include(if: true) { posts(first: 2) { title } }
              }
            }

            mutation { deleteUser(id: "1") }

            { me { id } }

            fragment UserParts on User { id name tags: friends { id } }
            """);
        var document = GraphQLDocument.Parse(text);
        Assert.Empty(document.Errors);
        var operations = document.Operations.ToList();
        Assert.Equal([GraphQLOperationKind.Query, GraphQLOperationKind.Mutation, GraphQLOperationKind.Query], operations.Select(operation => operation.Kind));
        Assert.True(operations[2].IsShorthand);
        var users = operations[0];
        Assert.Equal("Users", users.Name!.Value);
        Assert.Equal(["first", "role"], users.Variables.Select(variable => variable.Name.Value));
        Assert.Equal("Int", users.Variables[0].Type!.ToTypeRef().ToString());
        Assert.Equal("Role!", users.Variables[1].Type!.ToTypeRef().ToString());
        Assert.Equal("5", ((GraphQLScalarValue)users.Variables[0].DefaultValue!).Text);
        Assert.Equal("cached", Assert.Single(users.Directives).Name.Value);
        var everyone = Assert.IsType<GraphQLField>(Assert.Single(users.SelectionSet!.Selections));
        Assert.Equal(("everyone", "users"), (everyone.Alias!.Value, everyone.Name.Value));
        Assert.Equal(["first", "role", "filter"], everyone.Arguments!.Items.Select(argument => argument.Name.Value));
        var filter = Assert.IsType<GraphQLObjectValue>(everyone.Argument("filter")!.Value);
        Assert.Equal("ADMIN", ((GraphQLScalarValue)((GraphQLObjectValue)filter.Fields[1].Value!).Fields[0].Value!).Text);
        Assert.IsType<GraphQLFragmentSpread>(everyone.SelectionSet!.Selections[0]);
        var inline = Assert.IsType<GraphQLInlineFragment>(everyone.SelectionSet.Selections[1]);
        Assert.Equal("User", inline.TypeCondition!.Value);
        Assert.Equal("include", Assert.Single(inline.Directives).Name.Value);
        var fragment = Assert.Single(document.Fragments);
        Assert.Equal(("UserParts", "User"), (fragment.Name.Value, fragment.TypeCondition!.Value));
        Assert.Equal("{ deleteUser(id: \"1\") }", text[operations[1].SelectionSet!.Start..operations[1].SelectionSet!.End]);
        Assert.Same(users, document.OperationNamed("Users"));
    }

    [Fact]
    public void BrokenInputStillGivesTheStructureAroundTheCaret()
    {
        const string text = "query Q($id: ID!) { user(id: ) { na";
        var document = GraphQLDocument.Parse(text);
        Assert.NotEmpty(document.Errors);
        var operation = Assert.Single(document.Operations);
        var user = Assert.IsType<GraphQLField>(Assert.Single(operation.SelectionSet!.Selections));
        Assert.Equal("user", user.Name.Value);
        Assert.Null(user.Argument("id")!.Value);
        Assert.False(user.SelectionSet!.IsClosed);
        Assert.Equal(text.Length, user.SelectionSet.End);
        Assert.Equal("na", ((GraphQLField)user.SelectionSet.Selections[0]).Name.Value);
        Assert.Contains(document.Errors, error => error.Message.Contains("Expected a value", StringComparison.Ordinal));
        Assert.Contains(document.Errors, error => error.Message.Contains("not closed", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryPrefixOfADocumentParsesCompletesAndValidatesWithoutThrowing()
    {
        // Typing a query character by character passes through every one of these states.
        var text = N("""
            query Q($id: ID!, $f: UserFilter = { role: ADMIN }) {
              user(id: $id) { ...P posts(first: 2) @cached(ttl: 3) { title } }
              search(text: "a\"b") { ... on Post { title } __typename }
            }
            # a comment
            fragment P on User { a: name role }
            """);
        for (int length = 0; length <= text.Length; length++)
        {
            var prefix = text[..length];
            var document = GraphQLDocument.Parse(prefix);
            GraphQLValidator.Validate(document, Schema);
            GraphQLCompletion.Complete(Schema, document, length);
            GraphQLFormatter.Format(prefix);
            Assert.All(document.Errors, error => Assert.InRange(error.Start, 0, prefix.Length));
        }
    }

    [Fact]
    public void TheIntrospectionQueryIsItselfAValidDocument()
    {
        var document = GraphQLDocument.Parse(GraphQLIntrospection.Query);
        Assert.Empty(document.Errors);
        Assert.Equal(GraphQLIntrospection.OperationName, Assert.Single(document.Operations).Name!.Value);
    }

    [Fact]
    public void TheSchemaLanguageGivesTypesFieldsArgumentsAndRootTypes()
    {
        var schema = Schema;
        Assert.Equal(("Query", "Mutation", "Subscription"), (schema.QueryType, schema.MutationType, schema.SubscriptionType));
        var query = schema.Type("Query")!;
        Assert.Equal("The root of every query.", query.Description);
        var users = query.Field("users")!;
        Assert.Equal("[User!]!", users.Type.ToString());
        Assert.Equal("User", users.Type.NamedType);
        Assert.Equal("10", users.Argument("first")!.DefaultValue);
        Assert.False(users.Argument("first")!.IsRequired);
        Assert.True(query.Field("user")!.Argument("id")!.IsRequired);
        Assert.Equal("A user by id.", query.Field("user")!.Description);
        Assert.True(query.Field("viewer")!.IsDeprecated);
        Assert.Equal("Use me.", query.Field("viewer")!.DeprecationReason);
        Assert.Equal(GraphQLTypeKind.Union, schema.Type("SearchResult")!.Kind);
        Assert.Equal(["User", "Post"], schema.PossibleTypes(schema.Type("SearchResult")!));
        Assert.Equal(["User", "Post"], schema.PossibleTypes(schema.Type("Node")!));
        Assert.Equal(["ADMIN", "EDITOR", "VIEWER"], schema.Type("Role")!.EnumValues.Select(value => value.Name));
        Assert.True(schema.Type("Role")!.EnumValues[2].IsDeprecated);
        Assert.Equal("Can only read.", schema.Type("Role")!.EnumValues[2].Description);
        Assert.Equal("VIEWER", schema.Type("CreateUserInput")!.InputField("role")!.DefaultValue);
        Assert.Equal("DateTime", schema.Type("Post")!.Field("publishedAt")!.Type.ToString());
        Assert.Equal(GraphQLTypeKind.Scalar, schema.Type("ID")!.Kind);
        Assert.Equal(["ttl"], schema.Directive("cached")!.Arguments.Select(argument => argument.Name));
        Assert.NotNull(schema.Directive("include"));
        Assert.NotNull(schema.Field(schema.Type("Post")!, "__typename"));
        Assert.NotNull(schema.Field(query, "__schema"));
        Assert.Null(schema.Field(schema.Type("Post")!, "__schema"));
    }

    [Fact]
    public void SchemaLanguageWithoutASchemaBlockUsesTheConventionalRootNamesAndSkipsWhatItCannotRead()
    {
        var schema = GraphQLSchema.FromSdl(N("""
            extend schema @link(url: "https://specs.apollo.dev/federation/v2.0")
            type Query { a: Int }
            this is not a definition
            type Mutation { b(x: [[Int!]]!): String }
            """));
        Assert.Equal(("Query", "Mutation", null), (schema.QueryType, schema.MutationType, schema.SubscriptionType));
        Assert.Equal("[[Int!]]!", schema.Type("Mutation")!.Field("b")!.Argument("x")!.Type.ToString());
        Assert.Throws<GraphQLSchemaException>(() => GraphQLSchema.FromSdl("not a schema at all"));
    }

    private const string Introspection = """
        {"data":{"__schema":{
          "queryType":{"name":"Root"},"mutationType":null,"subscriptionType":null,
          "types":[
            {"kind":"OBJECT","name":"Root","description":"Entry.","fields":[
              {"name":"items","description":"All items.","args":[{"name":"ids","description":null,"type":{"kind":"NON_NULL","name":null,"ofType":{"kind":"LIST","name":null,"ofType":{"kind":"NON_NULL","name":null,"ofType":{"kind":"SCALAR","name":"ID","ofType":null}}}},"defaultValue":null}],
               "type":{"kind":"LIST","name":null,"ofType":{"kind":"OBJECT","name":"Item","ofType":null}},"isDeprecated":false,"deprecationReason":null}],
             "inputFields":null,"interfaces":[],"enumValues":null,"possibleTypes":null},
            {"kind":"OBJECT","name":"Item","description":null,"fields":[
              {"name":"id","description":null,"args":[],"type":{"kind":"NON_NULL","name":null,"ofType":{"kind":"SCALAR","name":"ID","ofType":null}},"isDeprecated":false,"deprecationReason":null},
              {"name":"old","description":null,"args":[],"type":{"kind":"SCALAR","name":"String","ofType":null},"isDeprecated":true,"deprecationReason":"Gone."}],
             "inputFields":null,"interfaces":[{"kind":"INTERFACE","name":"Thing","ofType":null}],"enumValues":null,"possibleTypes":null},
            {"kind":"INTERFACE","name":"Thing","description":null,"fields":[],"inputFields":null,"interfaces":[],"enumValues":null,"possibleTypes":[{"kind":"OBJECT","name":"Item","ofType":null}]},
            {"kind":"ENUM","name":"Size","description":null,"fields":null,"inputFields":null,"interfaces":null,"enumValues":[{"name":"S","description":null,"isDeprecated":false,"deprecationReason":null}],"possibleTypes":null},
            {"kind":"INPUT_OBJECT","name":"Range","description":null,"fields":null,"inputFields":[{"name":"from","description":null,"type":{"kind":"SCALAR","name":"Int","ofType":null},"defaultValue":"0"}],"interfaces":null,"enumValues":null,"possibleTypes":null},
            {"kind":"SCALAR","name":"ID","description":null,"fields":null,"inputFields":null,"interfaces":null,"enumValues":null,"possibleTypes":null}
          ],
          "directives":[{"name":"skip","description":"Skips.","locations":["FIELD"],"args":[{"name":"if","description":null,"type":{"kind":"NON_NULL","name":null,"ofType":{"kind":"SCALAR","name":"Boolean","ofType":null}},"defaultValue":null}]}]
        }}}
        """;

    [Fact]
    public void AnIntrospectionResultGivesTheSameModel()
    {
        var schema = GraphQLSchema.FromIntrospection(Introspection);
        Assert.Equal("Root", schema.QueryType);
        Assert.Null(schema.MutationType);
        var items = schema.Type("Root")!.Field("items")!;
        Assert.Equal("All items.", items.Description);
        Assert.Equal("[Item]", items.Type.ToString());
        Assert.Equal("[ID!]!", items.Argument("ids")!.Type.ToString());
        Assert.True(schema.Type("Item")!.Field("old")!.IsDeprecated);
        Assert.Equal(["Thing"], schema.Type("Item")!.Interfaces);
        Assert.Equal(["Item"], schema.PossibleTypes(schema.Type("Thing")!));
        Assert.Equal(GraphQLTypeKind.Enum, schema.Type("Size")!.Kind);
        Assert.Equal("0", schema.Type("Range")!.InputField("from")!.DefaultValue);
        Assert.Equal("Skips.", schema.Directive("skip")!.Description);
        // The bare __schema object and {"__schema": …} are read too.
        var data = System.Text.Json.Nodes.JsonNode.Parse(Introspection)!["data"]!;
        Assert.Equal("Root", GraphQLSchema.Read(data.ToJsonString()).QueryType);
        Assert.Equal("Root", GraphQLSchema.Read(data["__schema"]!.ToJsonString()).QueryType);
        Assert.Equal(GraphQLTypeKind.Object, GraphQLSchema.Read("type Query { a: Int }").Type("Query")!.Kind);
    }

    [Fact]
    public void AnswersWithoutASchemaSayWhatToDo()
    {
        var disabled = Assert.Throws<GraphQLSchemaException>(() => GraphQLIntrospection.ReadResponse(400, """{"errors":[{"message":"GraphQL introspection is not allowed"}]}"""));
        Assert.Contains("introspection is not allowed", disabled.Message, StringComparison.Ordinal);
        Assert.Contains("Load schema file", disabled.Message, StringComparison.Ordinal);
        var credentials = Assert.Throws<GraphQLSchemaException>(() => GraphQLIntrospection.ReadResponse(401, "Unauthorized"));
        Assert.Contains("credentials (401)", credentials.Message, StringComparison.Ordinal);
        var html = Assert.Throws<GraphQLSchemaException>(() => GraphQLIntrospection.ReadResponse(200, "<html></html>"));
        Assert.Contains("did not answer with JSON", html.Message, StringComparison.Ordinal);
        var empty = Assert.Throws<GraphQLSchemaException>(() => GraphQLIntrospection.ReadResponse(200, """{"data":null}"""));
        Assert.Contains("holds no schema", empty.Message, StringComparison.Ordinal);
        Assert.Equal("Root", GraphQLIntrospection.ReadResponse(200, Introspection).QueryType);
    }

    [Fact]
    public async Task SchemasAreCachedPerEndpointWithoutTheQueryStringOrUserName()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wpfstudio-graphql-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new GraphQLSchemaCache(directory);
            var endpoint = GraphQLSchemaCache.EndpointOf(new Uri("https://user:secret@api.example.com:8443/graphql?key=abc#x"));
            Assert.Equal("https://api.example.com:8443/graphql", endpoint);
            var fetchedAt = new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero);
            await cache.SaveAsync(new GraphQLCachedSchema { Endpoint = endpoint, FetchedAt = fetchedAt, Text = GraphQLTestSchema.Sdl, Source = "schema.graphql" });
            var loaded = await cache.LoadAsync(endpoint);
            Assert.NotNull(loaded);
            Assert.Equal((fetchedAt, "schema.graphql"), (loaded.FetchedAt, loaded.Source));
            Assert.Equal("Query", GraphQLSchema.Read(loaded.Text).QueryType);
            Assert.Null(await cache.LoadAsync("https://api.example.com:8443/other"));
            var file = Assert.Single(Directory.GetFiles(directory));
            Assert.DoesNotContain("secret", await File.ReadAllTextAsync(file), StringComparison.Ordinal);
            Assert.DoesNotContain("key=abc", await File.ReadAllTextAsync(file), StringComparison.Ordinal);
            await File.WriteAllTextAsync(file, "{ not json");
            Assert.Null(await cache.LoadAsync(endpoint));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
