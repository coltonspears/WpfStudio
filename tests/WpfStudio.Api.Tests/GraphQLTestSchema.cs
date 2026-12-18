using WpfStudio.Api.GraphQL;

namespace WpfStudio.Api.Tests;

/// <summary>A small schema with every kind of type, shared by the GraphQL tests.</summary>
internal static class GraphQLTestSchema
{
    public const string Sdl = """"
        schema { query: Query mutation: Mutation subscription: Subscription }

        """The root of every query."""
        type Query {
          "A user by id."
          user(id: ID!): User
          users(first: Int = 10, role: Role, filter: UserFilter): [User!]!
          search(text: String!): [SearchResult!]!
          node(id: ID!): Node
          viewer: User @deprecated(reason: "Use me.")
          me: User
        }

        type Mutation {
          createUser(input: CreateUserInput!): User!
          deleteUser(id: ID!): Boolean
        }

        type Subscription { userAdded: User! }

        interface Node { id: ID! }

        "Someone who can sign in."
        type User implements Node {
          id: ID!
          name: String
          role: Role!
          posts(first: Int, after: String): [Post!]!
          friends: [User!]!
        }

        type Post implements Node {
          id: ID!
          title: String!
          author: User!
          tags: [String!]
        }

        union SearchResult = User | Post

        enum Role {
          ADMIN
          EDITOR
          "Can only read."
          VIEWER @deprecated
        }

        input UserFilter { role: Role name: String nested: UserFilter }

        input CreateUserInput {
          name: String!
          role: Role = VIEWER
        }

        scalar DateTime

        "Caches the field."
        directive @cached(ttl: Int!) on FIELD

        extend type Post { publishedAt: DateTime }
        """";

    public static GraphQLSchema Schema { get; } = GraphQLSchema.FromSdl(Sdl);

    /// <summary>Text with \n line endings whatever the checkout uses, and the caret where | was.</summary>
    public static (string Text, int Caret) WithCaret(string marked)
    {
        var text = marked.ReplaceLineEndings("\n");
        var caret = text.IndexOf('|', StringComparison.Ordinal);
        Assert.True(caret >= 0, "The test text needs a | for the caret.");
        return (text.Remove(caret, 1), caret);
    }

    public static string N(string text) => text.ReplaceLineEndings("\n");
}
