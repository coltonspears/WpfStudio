using WpfStudio.Api.Models;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// What the response's JSON tree offers for one of its values: a test of it, and a name for a variable that holds it.
/// </summary>
internal static class JsonNodeChecks
{
    /// <summary>
    /// A test that the value stays what it is now: its type for an object or array, its value otherwise, or only that it
    /// is there when it is too long to compare whole.
    /// </summary>
    public static ResponseTest TestFor(JsonTreeNode node)
    {
        var test = new ResponseTest { Subject = TestSubject.JsonValue, Target = node.Path };
        if (node.IsContainer)
        {
            test.Operator = TestOperator.HasType;
            test.Expected = node.Type;
        }
        else if (node.Value is { } value)
        {
            test.Operator = TestOperator.Equals;
            test.Expected = value;
        }
        else
        {
            test.Operator = TestOperator.Exists;
        }

        return test;
    }

    /// <summary>
    /// The property's own name, or "value" for the root and for an item of an array, which have none.
    /// </summary>
    public static string SuggestVariable(JsonTreeNode node)
    {
        var name = node.Name
            .TrimStart('[')
            .TrimEnd(']')
            .Trim();

        return name.Length == 0 || name == "$" || char.IsDigit(name[0]) ? "value" : name;
    }
}
