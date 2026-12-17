using System.Text.Json.Nodes;
using WpfStudio.Api.GraphQL;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;
using static WpfStudio.Api.Tests.GraphQLTestSchema;

namespace WpfStudio.Api.Tests;

public sealed class GraphQLBuildingTests
{
    private static GraphQLFieldPath Query(params string[] fields) => new(GraphQLOperationKind.Query, fields);

    private static string Add(string text, GraphQLFieldPath path, string? operation = null)
    {
        var result = GraphQLQueryBuilder.Add(N(text), Schema, operation, path);
        Assert.Null(result.Problem);
        return result.Text;
    }

    [Fact]
    public void TickingAFieldInAnEmptyEditorWritesAWholeQueryWithVariablesForRequiredArguments()
    {
        var result = GraphQLQueryBuilder.Add("", Schema, null, Query("user", "posts", "title"));
        Assert.Equal(N("""
            query($id: ID!) {
              user(id: $id) {
                posts {
                  title
                }
              }
            }
            """), result.Text);
        Assert.Equal([("id", "ID!")], result.AddedVariables.Select(variable => (variable.Name, variable.Type.ToString())));
        Assert.Empty(GraphQLValidator.Validate(GraphQLDocument.Parse(result.Text), Schema));
    }

    [Fact]
    public void AnObjectFieldTickedOnItsOwnSelectsItsIdUntilItsFieldsAreTicked()
    {
        var text = Add("", Query("me"));
        Assert.Equal(N("query {\n  me {\n    id\n  }\n}"), text);
        Assert.Empty(GraphQLValidator.Validate(GraphQLDocument.Parse(text), Schema));
        Assert.Equal("query($text: String!) {\n  search(text: $text) {\n    __typename\n  }\n}", Add("", Query("search")));
        // The placeholder __typename gives way to the first field ticked.
        var replaced = GraphQLQueryBuilder.Add(N("{\n  me {\n    friends {\n      __typename\n    }\n  }\n}"), Schema, null, Query("me", "friends", "name"));
        Assert.Equal(N("{\n  me {\n    friends {\n      name\n    }\n  }\n}"), replaced.Text);
    }

    [Fact]
    public void TickingExtendsTheQueryWhereTheFieldBelongsAndKeepsEverythingElse()
    {
        const string start = """
            # My users
            query Users($id: ID!) {
              user(id: $id) {
                name # shown
              }
            }
            """;
        Assert.Equal(N("""
            # My users
            query Users($id: ID!) {
              user(id: $id) {
                name # shown
                posts {
                  title
                }
              }
            }
            """), Add(start, Query("user", "posts", "title")));
        // Already there: nothing changes.
        Assert.Equal(N(start), Add(start, Query("user", "name")));
        // A field with no selection yet gets braces; a one-line query stays on one line.
        Assert.Equal("{ me { friends { name } } }", Add("{ me { friends } }", Query("me", "friends", "name")));
        Assert.Equal("{ me { id posts { title } } }", Add("{ me { id } }", Query("me", "posts", "title")));
        Assert.Equal("{ me { id } users { id } }", Add("{ me { id } }", Query("users")));
    }

    [Fact]
    public void RequiredArgumentsReuseOrAddVariablesOfTheRightType()
    {
        // The operation already has $id of the right type: reused. A shorthand query becomes a query with variables.
        Assert.Equal("query($id: ID!) { me { id } user(id: $id) { id } }", Add("query($id: ID!) { me { id } }", Query("user")));
        Assert.Equal("query($id: ID!) { me { id } node(id: $id) { id } }", Add("{ me { id } }", Query("node")));
        // $id exists with another type: the new one is $id2.
        var result = GraphQLQueryBuilder.Add("query Q($id: String) { me { id } }", Schema, null, Query("user"));
        Assert.Equal("query Q($id: String, $id2: ID!) { me { id } user(id: $id2) { id } }", result.Text);
        Assert.Equal("id2", Assert.Single(result.AddedVariables).Name);
        Assert.Equal("mutation($input: CreateUserInput!) {\n  createUser(input: $input) {\n    id\n  }\n}",
            GraphQLQueryBuilder.Add("", Schema, null, new GraphQLFieldPath(GraphQLOperationKind.Mutation, ["createUser"])).Text);
    }

    [Fact]
    public void FieldsGoIntoTheChosenOperationOrANewOneOfTheRightKind()
    {
        const string two = "query A { me { id } }\n\nquery B { me { id } }";
        Assert.Equal("query A { me { id } }\n\nquery B { me { id } users { id } }", Add(two, Query("users"), "B"));
        Assert.Equal("query A { me { id } users { id } }\n\nquery B { me { id } }", Add(two, Query("users"), null));
        var mutation = GraphQLQueryBuilder.Add("query A { me { id } }", Schema, "A", new GraphQLFieldPath(GraphQLOperationKind.Mutation, ["deleteUser"]));
        Assert.Equal("query A { me { id } }\n\nmutation DeleteUser($id: ID!) {\n  deleteUser(id: $id)\n}", mutation.Text);
        Assert.NotNull(GraphQLQueryBuilder.Add("{ me { id }", Schema, null, Query("users")).Problem);
        Assert.Contains("no field", GraphQLQueryBuilder.Add("", Schema, null, Query("nope")).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperationAddedBesideAnotherIsNamedAndSoIsAnUnnamedOneAlreadyThere()
    {
        var deleteUser = new GraphQLFieldPath(GraphQLOperationKind.Mutation, ["deleteUser"]);
        string Added(string text) => GraphQLQueryBuilder.Add(text, Schema, null, deleteUser).Text;

        Assert.Equal("query A { me { id } }\n\nmutation DeleteUser($id: ID!) {\n  deleteUser(id: $id)\n}", Added("query A { me { id } }"));
        Assert.Equal("query Me { me { id } }\n\nmutation DeleteUser($id: ID!) {\n  deleteUser(id: $id)\n}", Added("{ me { id } }"));
        Assert.Equal("query Users($n: Int) { users(first: $n) { id } }\n\nmutation DeleteUser($id: ID!) {\n  deleteUser(id: $id)\n}", Added("query($n: Int) { users(first: $n) { id } }"));
        Assert.Equal("query DeleteUser { me { id } }\n\nmutation DeleteUser2($id: ID!) {\n  deleteUser(id: $id)\n}", Added("query DeleteUser { me { id } }"));
        Assert.Equal("query Me { me { id } }\nquery Me2 { users { id } }\n\nmutation DeleteUser($id: ID!) {\n  deleteUser(id: $id)\n}", Added("{ me { id } }\nquery Me2 { users { id } }"));
        foreach (var text in new[] { "query A { me { id } }", "{ me { id } }", "query($n: Int) { users(first: $n) { id } }", "{ me { id } }\nquery Me2 { users { id } }" })
        {
            var document = GraphQLDocument.Parse(Added(text));
            Assert.All(document.Operations, operation => Assert.True(operation.Name is { IsMissing: false }));
            Assert.Empty(GraphQLValidator.Validate(document, Schema));
        }
        // A lone operation needs no name.
        Assert.Equal("mutation($id: ID!) {\n  deleteUser(id: $id)\n}", Added(""));
    }

    [Fact]
    public void ContainsTellsTheExplorerWhichFieldsAreTicked()
    {
        var document = GraphQLDocument.Parse("query A { me { posts { title } } } mutation B { deleteUser(id: 1) }");
        Assert.True(GraphQLQueryBuilder.Contains(document, null, Query("me", "posts", "title")));
        Assert.True(GraphQLQueryBuilder.Contains(document, "B", Query("me")));
        Assert.False(GraphQLQueryBuilder.Contains(document, null, Query("me", "friends")));
        Assert.True(GraphQLQueryBuilder.Contains(document, null, new GraphQLFieldPath(GraphQLOperationKind.Mutation, ["deleteUser"])));
    }

    [Fact]
    public void UntickingRemovesTheFieldParentsItLeavesEmptyAndVariablesNothingElseUses()
    {
        const string text = """
            query Q($id: ID!, $n: Int) {
              user(id: $id) {
                posts(first: $n) {
                  title
                }
              }
              me { id }
            }
            """;
        Assert.Equal("query Q {\n  me { id }\n}", GraphQLQueryBuilder.Remove(N(text), null, Query("user", "posts", "title")).Text);
        Assert.Equal(N("""
            query Q($id: ID!, $n: Int) {
              user(id: $id) {
                posts(first: $n) {
                  title
                }
              }
            }
            """), GraphQLQueryBuilder.Remove(N(text), null, Query("me", "id")).Text);
        Assert.Equal("{ me { name } }", GraphQLQueryBuilder.Remove("{ me { id name } }", null, Query("me", "id")).Text);
        Assert.Equal("{ me { id } }", GraphQLQueryBuilder.Remove("{ me { id } }", null, Query("users")).Text);
        Assert.Equal("query($b: Int) { me { posts(first: $b) { id } } }", GraphQLQueryBuilder.Remove("query($a: ID!, $b: Int) { user(id: $a) { id } me { posts(first: $b) { id } } }", null, Query("user")).Text);
    }

    [Fact]
    public void EditsKeepTheLineEndingsTheQueryWasTypedWith()
    {
        const string crlf = "query {\r\n  me {\r\n    id\r\n  }\r\n}";
        var added = GraphQLQueryBuilder.Add(crlf, Schema, null, Query("me", "name")).Text;
        Assert.Equal("query {\r\n  me {\r\n    id\r\n    name\r\n  }\r\n}", added);
        Assert.Equal(crlf, GraphQLQueryBuilder.Remove(added, null, Query("me", "name")).Text);
        Assert.Equal("{\r\n  me {\r\n    id\r\n  }\r\n}", GraphQLFormatter.Format("{ me {\r\nid } }"));
    }

    [Fact]
    public void AddedVariablesGetAValueToFillInAndTypedJsonIsKept()
    {
        var added = new[]
        {
            new GraphQLAddedVariable("id", GraphQLTypeRef.NonNullOf(GraphQLTypeRef.Named("ID"))),
            new GraphQLAddedVariable("n", GraphQLTypeRef.Named("Int")),
            new GraphQLAddedVariable("role", GraphQLTypeRef.Named("Role")),
            new GraphQLAddedVariable("input", GraphQLTypeRef.NonNullOf(GraphQLTypeRef.Named("CreateUserInput"))),
            new GraphQLAddedVariable("tags", GraphQLTypeRef.ListOf(GraphQLTypeRef.Named("String"))),
            new GraphQLAddedVariable("kept", GraphQLTypeRef.Named("Int")),
        };
        var json = JsonNode.Parse(GraphQLQueryBuilder.AddToVariables("""{ "kept": 5 }""", added, Schema))!.AsObject();
        Assert.Equal("""{"kept":5,"id":"","n":0,"role":"ADMIN","input":{},"tags":[]}""", json.ToJsonString());
        Assert.Equal("{ not json", GraphQLQueryBuilder.AddToVariables("{ not json", added, Schema));
        Assert.Equal("{\n  \"x\": null\n}", N(GraphQLQueryBuilder.AddToVariables("", [new GraphQLAddedVariable("x", GraphQLTypeRef.Named("DateTime"))], Schema)));
    }

    [Fact]
    public void PrettifyLaysOutOneSelectionPerLineAndKeepsComments()
    {
        const string messy = "query Q($a:Int=1 $b:[String!]!){user(id:1,name:\"x\"){id,name # who\n posts(first:$a){title}...F ... on User@include(if:true){role}}} fragment F on User{id}";
        var pretty = GraphQLFormatter.Format(messy);
        Assert.Equal(N("""
            query Q($a: Int = 1, $b: [String!]!) {
              user(id: 1, name: "x") {
                id
                name # who
                posts(first: $a) {
                  title
                }
                ...F
                ... on User @include(if: true) {
                  role
                }
              }
            }

            fragment F on User {
              id
            }
            """), pretty);
        Assert.Equal(pretty, GraphQLFormatter.Format(pretty));
        Assert.Equal("{\n  users(filter: { role: ADMIN, nested: { name: \"a\" } }) {\n    id\n  }\n}", GraphQLFormatter.Format("{users(filter:{role:ADMIN nested:{name:\"a\"}}){id}}"));
        Assert.Equal("", GraphQLFormatter.Format("  "));
    }

    [Fact]
    public void TheBodyCarriesTheOperationNameWhenOneIsChosen()
    {
        Assert.Equal("""{"query":"query A { a }","operationName":"A","variables":{"x":1}}""", GraphQLBody.Compose("query A { a }", """{"x":1}""", text => text, "A"));
        Assert.Equal("""{"query":"{ a }"}""", GraphQLBody.Compose("{ a }", "", text => text, " "));
    }

    [Fact]
    public async Task PostSendsTheJsonBodyAndGetSendsTheQueryInTheAddress()
    {
        await using var server = new TestServer((_, _) => TestServer.Response(200, "OK", """{"data":{}}""", "Content-Type: application/json"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = new ApiCollection { Variables = [new("who", "Ann")] };
        var post = new ApiRequest
        {
            Method = "POST", Url = server.Address + "/graphql", BodyMode = BodyMode.GraphQL,
            Body = "query A { a } query B { b(name: \"{{who}}\") }", GraphQLVariables = """{ "n": 1 }""", GraphQLOperation = "B",
        };
        await sender.SendAsync(post, collection, null, CancellationToken.None);
        var get = ApiJson.Clone(post);
        get.Method = "GET";
        get.Query = [new("keep", "1")];
        await sender.SendAsync(get, collection, null, CancellationToken.None);

        var requests = server.Requests.ToArray();
        Assert.Equal("POST", requests[0].Method);
        var body = JsonNode.Parse(requests[0].Body)!;
        Assert.Equal(("B", "query A { a } query B { b(name: \"Ann\") }", 1), ((string?)body["operationName"], (string?)body["query"], (int?)body["variables"]!["n"]));
        Assert.Equal("GET", requests[1].Method);
        Assert.Equal("", requests[1].Body);
        var query = System.Web.HttpUtility.ParseQueryString(new Uri("http://x" + requests[1].Target).Query);
        Assert.Equal(("1", "query A { a } query B { b(name: \"Ann\") }", """{"n":1}""", "B"), (query["keep"], query["query"], query["variables"], query["operationName"]));
        Assert.Null(requests[1].Header("Content-Type"));
    }

    [Fact]
    public void CopyAsWritesAGetQueryIntoTheAddress()
    {
        var request = new ApiRequest { Method = "GET", Url = "https://api.example.com/graphql", BodyMode = BodyMode.GraphQL, Body = "{ me { id } }" };
        var snapshot = RequestSnapshot.Create(request, null, null);
        Assert.Equal("https://api.example.com/graphql?query=%7B%20me%20%7B%20id%20%7D%20%7D", snapshot.Address.AbsoluteUri);
        Assert.False(snapshot.HasBody);
        request.Method = "POST";
        request.GraphQLOperation = "Me";
        Assert.Contains("\"operationName\":\"Me\"", RequestSnapshot.Create(request, null, null).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PercentSignsInAGetQueryReachTheServerAsTyped()
    {
        await using var server = new TestServer((_, _) => TestServer.Response(200, "OK", """{"data":{}}""", "Content-Type: application/json"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        const string text = "query P%41 { search(text: \"%20 and %22 and 100%\") }";
        var request = new ApiRequest
        {
            Method = "GET", Url = server.Address + "/graphql", BodyMode = BodyMode.GraphQL,
            Body = text, GraphQLVariables = """{ "q": "%7B%22" }""", GraphQLOperation = "P%41",
        };
        await sender.SendAsync(request, null, null, CancellationToken.None);

        var query = System.Web.HttpUtility.ParseQueryString(new Uri("http://x" + server.Requests.Single().Target).Query);
        Assert.Equal((text, """{"q":"%7B%22"}""", "P%41"), (query["query"], query["variables"], query["operationName"]));
        // Copy as and the request snapshot write the same address.
        var copied = System.Web.HttpUtility.ParseQueryString(RequestSnapshot.Create(request, null, null).Address.Query);
        Assert.Equal((text, """{"q":"%7B%22"}""", "P%41"), (copied["query"], copied["variables"], copied["operationName"]));
    }

    [Fact]
    public void TheOperationNameIsSavedOnlyWhenSet()
    {
        Assert.DoesNotContain("graphQLOperation", System.Text.Json.JsonSerializer.Serialize(new ApiRequest(), ApiJson.Options), StringComparison.Ordinal);
        var saved = System.Text.Json.JsonSerializer.Serialize(new ApiRequest { GraphQLOperation = "B" }, ApiJson.Options);
        Assert.Equal("B", System.Text.Json.JsonSerializer.Deserialize<ApiRequest>(saved, ApiJson.Options)!.GraphQLOperation);
    }
}
