using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>Recognizes the tests of xUnit, NUnit and MSTest by their attributes, including attributes a project derived from those.</summary>
internal static class TestMethods
{
    private static readonly HashSet<string> Frameworks = new(StringComparer.OrdinalIgnoreCase)
    { "xunit.core", "xunit.v3.core", "xunit.v3.core.aot", "nunit.framework", "Microsoft.VisualStudio.TestPlatform.TestFramework", "MSTest.TestFramework" };

    /// <summary>Whether the project references a test framework. A library of test helpers does too, and then simply declares no tests.</summary>
    public static bool HasFramework(Project project) => project.MetadataReferences.OfType<PortableExecutableReference>()
        .Any(reference => reference.FilePath is { } path && Frameworks.Contains(Path.GetFileNameWithoutExtension(path)));

    public static bool IsTest(IMethodSymbol method) => method.MethodKind == MethodKind.Ordinary && method.GetAttributes().Any(attribute => IsTestAttribute(attribute.AttributeClass));

    /// <summary>What can be run from above this declaration: a test, or the tests of a class. Null for anything else.</summary>
    public static TestLens? LensOf(ISymbol symbol) => symbol switch
    {
        // The tests of an abstract class run as those of the classes that inherit them.
        IMethodSymbol method when IsRunnable(method.ContainingType) && IsTest(method) => new(FullName(method.ContainingType), method.Name),
        INamedTypeSymbol type when All(type).Any() => new(FullName(type), null),
        _ => null
    };

    /// <summary>The tests that run as this type's, those it inherits from source included.</summary>
    public static IEnumerable<IMethodSymbol> All(INamedTypeSymbol type)
    {
        if (!IsRunnable(type)) yield break;
        var overridden = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        for (INamedTypeSymbol? current = type; current is { SpecialType: not SpecialType.System_Object } && current.DeclaringSyntaxReferences.Length > 0; current = current.BaseType)
            foreach (var method in current.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.OverriddenMethod is { } replaced) overridden.Add(replaced.OriginalDefinition);
                if (!overridden.Contains(method.OriginalDefinition) && IsTest(method)) yield return method;
            }
    }

    /// <summary>The type's full name as test adapters write it: nested types after a plus, and generic ones with their number of parameters.</summary>
    public static string FullName(INamedTypeSymbol type)
    {
        var name = type.MetadataName;
        for (var outer = type.ContainingType; outer is not null; outer = outer.ContainingType) name = outer.MetadataName + "+" + name;
        return type.ContainingNamespace is { IsGlobalNamespace: false } space ? space.ToDisplayString() + "." + name : name;
    }

    // A generic class only runs as the one it is made into, by a class that inherits it or, with NUnit, an attribute.
    private static bool IsRunnable(INamedTypeSymbol type) => type is { TypeKind: TypeKind.Class, IsGenericType: false } && (!type.IsAbstract || type.IsStatic);

    private static bool IsTestAttribute(INamedTypeSymbol? attribute)
    {
        if (attribute is null) return false;
        for (var type = attribute; type is not null; type = type.BaseType)
            if (type.Name is "FactAttribute" && IsIn(type, "Xunit") || type.Name is "TestMethodAttribute" && IsIn(type, "Microsoft.VisualStudio.TestTools.UnitTesting")) return true;
        return attribute.AllInterfaces.Any(contract => contract.Name is "ITestBuilder" or "ISimpleTestBuilder" && IsIn(contract, "NUnit.Framework.Interfaces")
            || contract.Name is "IFactAttribute" && IsIn(contract, "Xunit.v3"));
    }

    private static bool IsIn(INamedTypeSymbol type, string space) => type.ContainingNamespace.ToDisplayString() == space;
}
