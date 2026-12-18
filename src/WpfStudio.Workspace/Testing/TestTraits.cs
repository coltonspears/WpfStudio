using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Testing;

/// <summary>
/// Reads the traits a test carries from the attributes in its source: xUnit's <c>[Trait("Category", "x")]</c>, NUnit's <c>[Category("x")]</c>
/// and <c>[Property("Name", "Value")]</c>, MSTest's <c>[TestCategory("x")]</c>, <c>[TestProperty("Name", "Value")]</c> and <c>[Priority(1)]</c>.
/// Those on the class, and on the classes it inherits from, count for each of its tests, as the frameworks count them.
/// </summary>
internal static class TestTraits
{
    private const string XUnit = "Xunit", NUnit = "NUnit.Framework", MSTest = "Microsoft.VisualStudio.TestTools.UnitTesting";

    /// <summary>The traits of <paramref name="method"/> when it runs as a test of <paramref name="type"/>, each once, in the order they are written.</summary>
    public static IReadOnlyList<TestTrait> Of(IMethodSymbol method, INamedTypeSymbol type)
    {
        var traits = new List<TestTrait>();
        foreach (var attribute in method.GetAttributes()) Read(attribute, traits);
        for (INamedTypeSymbol? current = type; current is { SpecialType: not SpecialType.System_Object }; current = current.BaseType)
            foreach (var attribute in current.GetAttributes()) Read(attribute, traits);
        return traits.Count == 0 ? [] : traits.Distinct().ToArray();
    }

    private static void Read(AttributeData attribute, List<TestTrait> traits)
    {
        if (attribute.AttributeClass is not { } type) return;
        var arguments = attribute.ConstructorArguments;
        string? Text(int index) => index < arguments.Length && arguments[index] is { Kind: not TypedConstantKind.Array, Value: { } value } ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : null;
        if (Is(type, "TraitAttribute", XUnit))
        {
            if (Text(0) is { Length: > 0 } name && Text(1) is { } value) traits.Add(new(name, value, TestFramework.XUnit));
        }
        else if (Is(type, "TestCategoryAttribute", MSTest))
        {
            if (Text(0) is { Length: > 0 } value) traits.Add(new("Category", value, TestFramework.MSTest));
        }
        else if (Is(type, "TestPropertyAttribute", MSTest))
        {
            if (Text(0) is { Length: > 0 } name && Text(1) is { } value) traits.Add(new(name, value, TestFramework.MSTest));
        }
        else if (Is(type, "PriorityAttribute", MSTest))
        {
            if (Text(0) is { } value) traits.Add(new("Priority", value, TestFramework.MSTest));
        }
        else if (Is(type, "PropertyAttribute", NUnit))
        {
            if (Text(0) is { Length: > 0 } name && Text(1) is { } value) traits.Add(new(name, value, TestFramework.NUnit));
        }
        else if (DerivesFrom(type, "CategoryAttribute", NUnit))
        {
            // A category attribute of the project's own without a name is named after its class, as NUnit names it.
            var value = Text(0) ?? (type.Name.EndsWith("Attribute", StringComparison.Ordinal) ? type.Name[..^"Attribute".Length] : type.Name);
            if (value.Length > 0) traits.Add(new("Category", value, TestFramework.NUnit));
        }
    }

    private static bool Is(INamedTypeSymbol type, string name, string space) => type.Name == name && type.ContainingNamespace.ToDisplayString() == space;

    private static bool DerivesFrom(INamedTypeSymbol type, string name, string space)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType) if (Is(current, name, space)) return true;
        return false;
    }
}
