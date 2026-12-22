using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Tests;

/// <summary>Traits read from each framework's attributes, and the filters that run the tests that carry them.</summary>
public sealed class TestTraitsTests
{
    private const string Frameworks = """
        namespace Xunit
        {
            public sealed class FactAttribute : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
            public sealed class TraitAttribute(string name, string value) : System.Attribute { }
        }
        namespace NUnit.Framework
        {
            public sealed class TestAttribute : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
            public class CategoryAttribute : System.Attribute { public CategoryAttribute() { } public CategoryAttribute(string name) { } }
            [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
            public class PropertyAttribute(string name, string value) : System.Attribute { }
        }
        namespace Microsoft.VisualStudio.TestTools.UnitTesting
        {
            public sealed class TestMethodAttribute : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
            public sealed class TestCategoryAttribute(string category) : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
            public sealed class TestPropertyAttribute(string name, string value) : System.Attribute { }
            public sealed class PriorityAttribute(int priority) : System.Attribute { }
        }
        """;

    private const string Tests = """
        namespace Shop
        {
            [Xunit.Trait("Area", "Checkout")]
            public abstract class CheckoutBase { }
            [Xunit.Trait("Category", "Slow")]
            public class XTests : CheckoutBase
            {
                [Xunit.Fact, Xunit.Trait("Category", "Integration"), Xunit.Trait("Category", "Slow")] public void Pays() { }
                [Xunit.Fact] public void Plain() { }
            }
            public sealed class SmokeAttribute : NUnit.Framework.CategoryAttribute { }
            [NUnit.Framework.Category("Nightly")]
            public class NTests
            {
                [NUnit.Framework.Test, NUnit.Framework.Category("Database"), NUnit.Framework.Property("Owner", "Ann"), Smoke] public void Saves() { }
            }
            public class MTests
            {
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod, Microsoft.VisualStudio.TestTools.UnitTesting.TestCategory("Ui"),
                 Microsoft.VisualStudio.TestTools.UnitTesting.TestProperty("Bug", "42"), Microsoft.VisualStudio.TestTools.UnitTesting.Priority(1)] public void Shows() { }
            }
        }
        """;

    private static async Task<IReadOnlyList<TestTrait>> TraitsAsync(string type, string method)
    {
        using var fixture = RoslynFixture.Create(Tests, Frameworks);
        var compilation = (await fixture.Document.Project.GetCompilationAsync())!;
        var symbol = compilation.GetTypeByMetadataName(type)!;
        return TestTraits.Of(symbol.GetMembers(method).OfType<IMethodSymbol>().Single(), symbol);
    }

    [Fact]
    public async Task XunitTraitsComeFromTheMethodTheClassAndTheClassesItInherits()
    {
        Assert.Equal([new("Category", "Integration", TestFramework.XUnit), new("Category", "Slow", TestFramework.XUnit), new("Area", "Checkout", TestFramework.XUnit)],
            await TraitsAsync("Shop.XTests", "Pays"));
        Assert.Equal([new("Category", "Slow", TestFramework.XUnit), new("Area", "Checkout", TestFramework.XUnit)], await TraitsAsync("Shop.XTests", "Plain"));
    }

    [Fact]
    public async Task NUnitCategoriesAndPropertiesAreTraits()
    {
        // A category attribute of the project's own is named after its class.
        Assert.Equal([new("Category", "Database", TestFramework.NUnit), new("Owner", "Ann", TestFramework.NUnit), new("Category", "Smoke", TestFramework.NUnit), new("Category", "Nightly", TestFramework.NUnit)],
            await TraitsAsync("Shop.NTests", "Saves"));
    }

    [Fact]
    public async Task MSTestCategoriesPropertiesAndPrioritiesAreTraits() =>
        Assert.Equal([new("Category", "Ui", TestFramework.MSTest), new("Bug", "42", TestFramework.MSTest), new("Priority", "1", TestFramework.MSTest)],
            await TraitsAsync("Shop.MTests", "Shows"));

    [Fact]
    public void EachFrameworkFiltersByItsOwnTraitProperty()
    {
        Assert.Equal("Category=Slow", TestFilter.ForTraits([new("Category", "Slow", TestFramework.XUnit)]));
        Assert.Equal("Area=Checkout|Category=Slow", TestFilter.ForTraits([new("Area", "Checkout", TestFramework.XUnit), new("Category", "Slow", TestFramework.XUnit)]));
        Assert.Equal("TestCategory=Database", TestFilter.ForTraits([new("Category", "Database", TestFramework.NUnit)]));
        Assert.Equal("Owner=Ann", TestFilter.ForTraits([new("Owner", "Ann", TestFramework.NUnit)]));
        Assert.Equal("TestCategory=Ui", TestFilter.ForTraits([new("Category", "Ui", TestFramework.MSTest)]));
        Assert.Equal("Priority=1", TestFilter.ForTraits([new("Priority", "1", TestFramework.MSTest)]));
        // MSTest's adapter cannot pick tests out by a TestProperty, so they are run by name instead.
        Assert.Null(TestFilter.ForTraits([new("Bug", "42", TestFramework.MSTest)]));
        Assert.Null(TestFilter.ForTraits([]));
    }

    [Fact]
    public void FilterOperatorsInNamesAndValuesAreEscaped()
    {
        Assert.Equal(@"Category=a\(b\)\&c\|d\=e\!f\~g\\h", TestFilter.ForTraits([new("Category", @"a(b)&c|d=e!f~g\h", TestFramework.XUnit)]));
        Assert.Equal(@"Team\=Red=x", TestFilter.ForTraits([new("Team=Red", "x", TestFramework.XUnit)]));
        Assert.Equal(@"FullyQualifiedName=Shop.Odd\(1\)\|\&\=\!\~.Run|FullyQualifiedName~Shop.Odd\(1\)\|\&\=\!\~.Run\(|(FullyQualifiedName~Shop.Odd\(1\)\|\&\=\!\~\(&(FullyQualifiedName~\).Run))",
            TestFilter.ForMethods([new("Shop.Odd(1)|&=!~", "Run")]));
    }
}
