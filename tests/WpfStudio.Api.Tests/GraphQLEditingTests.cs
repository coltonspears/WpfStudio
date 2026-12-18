using WpfStudio.Api.GraphQL;
using static WpfStudio.Api.Tests.GraphQLTestSchema;

namespace WpfStudio.Api.Tests;

public sealed class GraphQLEditingTests
{
    private static GraphQLCompletionResult CompleteAt(string marked)
    {
        var (text, caret) = WithCaret(marked);
        return GraphQLCompletion.Complete(Schema, text, caret);
    }

    private static List<string> Labels(string marked) => CompleteAt(marked).Items.Select(item => item.Label).ToList();

    [Theory]
    // Fields of the root type, of a nested type, after an alias, and of a fragment's type.
    [InlineData("{ | }", "user,users,search,node,viewer,me,__typename", "id")]
    [InlineData("query { us| }", "user,users", "title")]
    [InlineData("query { user(id: 1) { | } }", "id,name,role,posts,friends,__typename", "user")]
    [InlineData("query { user(id: 1) { posts { t| } } }", "title,tags,author", "name")]
    [InlineData("{ me { friends { |", "id,name", "title")]
    [InlineData("{ a: | }", "user,me", "")]
    [InlineData("fragment F on Post { | }", "title,author,publishedAt", "name")]
    [InlineData("{ search(text: \"x\") { ... on Post { | } } }", "title", "name")]
    // Arguments: all, the ones not given yet, required first.
    [InlineData("{ users(|) }", "first,role,filter", "")]
    [InlineData("{ users(first: 1, |) }", "role,filter", "first")]
    [InlineData("{ user(|) }", "id", "first")]
    [InlineData("{ me { posts(f|) } }", "first,after", "")]
    [InlineData("{ me @cached(|) { id } }", "ttl", "")]
    // Values: enum values, booleans, input object fields, nested input fields, list items.
    [InlineData("{ users(role: |) }", "ADMIN,EDITOR,VIEWER", "true")]
    [InlineData("{ users(role: E|) }", "ADMIN,EDITOR,VIEWER", "")]
    [InlineData("{ users(filter: { | }) }", "role,name,nested", "first")]
    [InlineData("{ users(filter: { role: ADMIN, n| }) }", "name,nested", "role")]
    [InlineData("{ users(filter: { nested: { role: | } }) }", "ADMIN,VIEWER", "")]
    [InlineData("{ users(filter: { role: |", "ADMIN", "")]
    [InlineData("query($b: Boolean) { me @include(if: |) { id } }", "true,false,$b", "")]
    // Types after on, in fragments and inline fragments; input types for variables.
    [InlineData("fragment F on | { id }", "User,Post,Query,Node,SearchResult", "Role")]
    [InlineData("{ search(text: \"\") { ... on | } }", "User,Post,SearchResult", "Query")]
    [InlineData("query($id: |) { me { id } }", "Role,UserFilter,CreateUserInput,DateTime", "User")]
    // Fragments after the spread, only those that can apply.
    [InlineData("{ me { ...| } } fragment UserBits on User { id } fragment PostBits on Post { id }", "on,UserBits", "PostBits")]
    [InlineData("{ me { ...Us| } } fragment UserBits on User { id }", "UserBits", "")]
    // Directives after @, keywords at the top level.
    [InlineData("{ me @| { id } }", "cached,include,skip", "")]
    [InlineData("|", "query,mutation,subscription,fragment", "user")]
    [InlineData("{ me { id } }\n|", "query,fragment", "")]
    public void CompletionOffersWhatFitsTheCaret(string marked, string expected, string absent)
    {
        var labels = Labels(marked);
        foreach (var label in expected.Split(',', StringSplitOptions.RemoveEmptyEntries)) Assert.Contains(label, labels);
        foreach (var label in absent.Split(',', StringSplitOptions.RemoveEmptyEntries)) Assert.DoesNotContain(label, labels);
    }

    [Fact]
    public void VariablesOfTheRightTypeAreOfferedAndADollarIsNotTypedTwice()
    {
        const string declared = "query($id: ID!, $other: ID, $n: Int) { user(id: ";
        Assert.Equal(["$id", "$other"], Labels(declared + "|) { id } }").Where(label => label.StartsWith('$')));
        var afterDollar = CompleteAt(declared + "$|) { id } }");
        Assert.Equal(["id", "other"], afterDollar.Items.Select(item => item.Label));
        Assert.Equal(GraphQLCompletionKind.Variable, afterDollar.Items[0].Kind);
        Assert.Empty(Labels("query($i|: ID) { me { id } }"));
    }

    [Fact]
    public void TheEntryReplacesTheWholeWordAroundTheCaretAndCarriesTypeAndDescription()
    {
        var (text, caret) = WithCaret("{ us|er(id: 1) { id } }");
        var result = GraphQLCompletion.Complete(Schema, text, caret);
        Assert.Equal((2, 4), (result.ReplaceStart, result.ReplaceLength));
        var user = result.Items.Single(item => item.Label == "user");
        Assert.Equal((GraphQLCompletionKind.Field, "(id: ID!): User", "A user by id."), (user.Kind, user.Detail, user.Description));
        var viewer = result.Items.Single(item => item.Label == "viewer");
        Assert.True(viewer.IsDeprecated);
        Assert.Contains("Use me.", viewer.Description, StringComparison.Ordinal);
        var argument = CompleteAt("{ user(|) }").Items.Single();
        Assert.Equal(("id: ", "ID!"), (argument.InsertText, argument.Detail));
    }

    [Fact]
    public void NothingIsOfferedInCommentsStringsOrWithoutASchema()
    {
        Assert.Empty(Labels("{ me { # na| \n id } }"));
        Assert.Empty(Labels("{ search(text: \"us|\") { __typename } }"));
        var (text, caret) = WithCaret("{ me { | } }");
        Assert.Empty(GraphQLCompletion.Complete(null, text, caret).Items);
    }

    private static List<GraphQLDiagnostic> Check(string query, GraphQLSchema? schema = null) =>
        GraphQLValidator.Validate(GraphQLDocument.Parse(N(query)), schema ?? Schema).ToList();

    private static void Problem(string query, string message, string at)
    {
        var text = N(query);
        var diagnostics = Check(text);
        var found = diagnostics.FirstOrDefault(diagnostic => diagnostic.Message.Contains(message, StringComparison.Ordinal));
        Assert.True(found is not null, $"Expected '{message}' among: {string.Join(" | ", diagnostics.Select(diagnostic => diagnostic.Message))}");
        Assert.Equal(at, text.Substring(found.Start, found.Length));
    }

    [Fact]
    public void AValidDocumentHasNoProblems()
    {
        Assert.Empty(Check("""
            query Users($first: Int, $role: Role = VIEWER, $filter: UserFilter, $id: ID!) {
              users(first: $first, role: $role, filter: $filter) { id name role ...Bits }
              user(id: $id) { posts(first: 2, after: "x") { title tags author { __typename } } }
              search(text: "a") { __typename ... on Post { title } ... on User { name } }
              node(id: 7) { id ... on Post { title } }
              __schema { queryType { name } }
            }

            mutation Create { createUser(input: { name: "Ann", role: ADMIN }) { id } }

            fragment Bits on User { friends @include(if: true) { id } }
            """));
    }

    [Fact]
    public void UnknownFieldsArgumentsTypesAndFragmentsAreReportedWhereTheyAre()
    {
        Problem("{ me { nmae } }", "User has no field nmae. Did you mean name?", "nmae");
        Problem("{ users(frist: 1) { id } }", "users has no argument frist. Did you mean first?", "frist");
        Problem("{ user { id } }", "user needs the argument id (ID!).", "user");
        Problem("{ me { ...Missing } }", "There is no fragment named Missing", "Missing");
        Problem("fragment F on Nope { id } { me { ...F } }", "There is no type named Nope", "Nope");
        Problem("query($x: Usr) { me { id } }", "There is no type named Usr. Did you mean User?", "Usr");
        Problem("query($x: User) { me { id } }", "$x cannot be a User", "User");
        Problem("{ me @cache(ttl: 1) { id } }", "There is no directive @cache", "cache");
        Problem("{ search(text: \"a\") { title } }", "SearchResult is a union", "title");
        Problem("{ me { posts { title } ... on Post { title } } }", "A User can never be a Post", "Post");
        Problem("subscription { userAdded { id } } mutation { nope }", "Mutation has no field nope", "nope");
    }

    [Fact]
    public void SelectionsMustMatchWhetherAFieldHasFields()
    {
        Problem("{ me }", "me returns User: choose its fields", "me");
        Problem("{ me { name { x } } }", "name is a String and has no fields to select.", "{ x }");
    }

    [Fact]
    public void ValuesAreCheckedAgainstTheArgumentsTypes()
    {
        Problem("{ users(role: OWNER) { id } }", "Role has no value OWNER", "OWNER");
        Problem("{ users(role: \"ADMIN\") { id } }", "Write Role values without quotes, as ADMIN.", "\"ADMIN\"");
        Problem("{ users(first: \"ten\") { id } }", "first takes Int: write a whole number.", "\"ten\"");
        Problem("{ user(id: null) { id } }", "id cannot be null", "null");
        Problem("{ users(filter: { rol: ADMIN }) { id } }", "UserFilter has no field rol. Did you mean role?", "rol");
        Problem("mutation { createUser(input: { role: ADMIN }) { id } }", "CreateUserInput needs the field name (String!).", "{ role: ADMIN }");
        Problem("{ users(filter: { nested: { role: BOSS } }) { id } }", "Role has no value BOSS", "BOSS");
        Assert.Empty(Check("{ user(id: 7) { posts(first: 1) { id } } node(id: \"x\") { id } }"));
    }

    [Fact]
    public void VariablesMustBeDefinedUsedAndOfACompatibleType()
    {
        Problem("{ user(id: $id) { id } }", "$id is not defined: add it to the operation's variables, as ($id: Type).", "$id");
        Problem("query($id: String!) { user(id: $id) { id } }", "$id is String!, but id takes ID!.", "$id");
        Problem("query($id: ID) { user(id: $id) { id } }", "$id is ID, but id takes ID!.", "$id");
        Problem("query($role: [Role]) { users(role: $role) { id } }", "$role is [Role], but role takes Role.", "$role");
        Problem("query($unused: Int) { me { id } }", "$unused is not used.", "unused");
        Assert.Equal(GraphQLSeverity.Warning, Check("query($unused: Int) { me { id } }").Single().Severity);
        // A default makes a nullable variable acceptable where a value is required; a fragment's variables count as used.
        Assert.Empty(Check("query($id: ID = \"1\") { user(id: $id) { id } }"));
        Assert.Empty(Check("query($n: Int) { me { ...P } } fragment P on User { posts(first: $n) { id } }"));
        Assert.True(GraphQLValidator.Allowed(GraphQLTypeRef.NonNullOf(GraphQLTypeRef.Named("Int")), false, GraphQLTypeRef.Named("Int")));
        Assert.False(GraphQLValidator.Allowed(GraphQLTypeRef.ListOf(GraphQLTypeRef.Named("Int")), false, GraphQLTypeRef.Named("Int")));
    }

    [Fact]
    public void OperationsNeedNamesWhenThereAreSeveralAndTheServerMustHaveTheirKind()
    {
        Problem("query { me { id } } query B { me { id } }", "Name this operation", "query");
        Problem("query B { me { id } } { me { id } }", "Name this operation", "{");
        Problem("query A { me { id } } query A { me { id } }", "There is already an operation named A.", "A");
        var noMutations = GraphQLSchema.FromSdl("type Query { a: Int }");
        Assert.Contains(GraphQLValidator.Validate(GraphQLDocument.Parse("mutation { a }"), noMutations), diagnostic => diagnostic.Message == "This server has no mutation operations.");
    }

    [Fact]
    public void WithoutASchemaOnlyTheDocumentItselfIsChecked()
    {
        var diagnostics = GraphQLValidator.Validate(GraphQLDocument.Parse("{ anything(x: $y) { ...Nope } "), null);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("not closed", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("$y is not defined", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Contains("no fragment named Nope", StringComparison.Ordinal));
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Message.Contains("has no field", StringComparison.Ordinal));
    }
}
