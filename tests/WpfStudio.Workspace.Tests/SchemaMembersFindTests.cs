using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// <see cref="SchemaMembers.Find"/> looks members up by name; these tests hold it to the member that
/// <see cref="SchemaMembers.Attached"/> and <see cref="SchemaMembers.Instance"/> list first under that name.
/// </summary>
public sealed class SchemaMembersFindTests
{
    private static readonly Lazy<CSharpCompilation> Fixture = new(CreateCompilation);

    [Fact]
    public void FindAgreesWithTheEnumerationsForEveryWpfType()
    {
        var compilation = Fixture.Value;
        var assemblies = compilation.References.Select(compilation.GetAssemblyOrModuleSymbol).OfType<IAssemblySymbol>()
            .Where(assembly => assembly.Name is "PresentationFramework" or "PresentationCore" or "WindowsBase");
        var types = assemblies.SelectMany(assembly => Types(assembly.GlobalNamespace))
            .Where(type => type.DeclaredAccessibility == Accessibility.Public && type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface)
            .ToArray();
        Assert.True(types.Length > 1000, $"Only {types.Length} WPF types were found.");
        var checkedNames = 0;
        foreach (var type in types) checkedNames += Compare(type);
        Assert.True(checkedNames > 10000, $"Only {checkedNames} names were compared.");
    }

    [Fact]
    public void FindAgreesWithTheEnumerationsOnEdgeCases()
    {
        var compilation = Fixture.Value;
        foreach (var name in new[] { "Edges.Base", "Edges.Derived", "Edges.Attachments", "Edges.MoreAttachments", "Edges.Overloaded" })
            Compare(compilation.GetTypeByMetadataName(name)!);

        var attachments = compilation.GetTypeByMetadataName("Edges.Attachments")!;
        // A getter alone still makes an attached member, a setter wins over it, and a single adder with a routed field is an event.
        Assert.False(SchemaMembers.Find(attachments, "Behaviors", attached: true)!.CanWrite);
        Assert.Equal("SetBadge", SchemaMembers.Find(attachments, "Badge", attached: true)!.Symbol.Name);
        Assert.True(SchemaMembers.Find(attachments, "Ping", attached: true)!.IsEvent);
        // Overloaded adders and adders without a routed field are not attached events.
        Assert.Null(SchemaMembers.Find(compilation.GetTypeByMetadataName("Edges.Overloaded")!, "Ping", attached: true));
        Assert.Null(SchemaMembers.Find(attachments, "Unrouted", attached: true));
        // A derived property that hides a base one is the one found.
        var derived = compilation.GetTypeByMetadataName("Edges.Derived")!;
        Assert.Equal("Edges.Derived", SchemaMembers.Find(derived, "Caption")!.Symbol.ContainingType.ToDisplayString());
    }

    private static int Compare(INamedTypeSymbol type)
    {
        var instance = SchemaMembers.Instance(type).ToDictionary(member => member.Name, StringComparer.Ordinal);
        var attached = SchemaMembers.Attached(type).ToDictionary(member => member.Name, StringComparer.Ordinal);
        var names = instance.Keys.Concat(attached.Keys).Concat(["", "Nope", "Set", "Get", "Handler", "Item", "this[]"]).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var name in names)
        {
            AssertSame(instance.GetValueOrDefault(name), SchemaMembers.Find(type, name), type, name, false);
            AssertSame(attached.GetValueOrDefault(name) ?? instance.GetValueOrDefault(name), SchemaMembers.Find(type, name, attached: true), type, name, true);
        }
        return names.Length;
    }

    private static void AssertSame(SchemaMember? expected, SchemaMember? actual, INamedTypeSymbol type, string name, bool attached)
    {
        var where = $"{type.ToDisplayString()}.{name} (attached: {attached})";
        if (expected is null)
        {
            Assert.True(actual is null, where);
            return;
        }
        Assert.True(actual is not null, where);
        Assert.True(expected.Name == actual.Name && SymbolEqualityComparer.Default.Equals(expected.Symbol, actual.Symbol)
            && SymbolEqualityComparer.Default.Equals(expected.ValueType, actual.ValueType) && expected.CanWrite == actual.CanWrite
            && expected.IsEvent == actual.IsEvent && expected.IsAttached == actual.IsAttached, $"{where}: expected {expected}, found {actual}");
    }

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol space)
    {
        foreach (var type in space.GetTypeMembers())
        {
            yield return type;
            foreach (var nested in type.GetTypeMembers()) yield return nested;
        }
        foreach (var child in space.GetNamespaceMembers())
        foreach (var type in Types(child)) yield return type;
    }

    private static CSharpCompilation CreateCompilation()
    {
        // Read framework reference metadata, never load or instantiate WPF types.
        var wpfPaths = Directory.GetFiles(WindowsDesktopReferences.Directory(), "*.dll");
        var wpfNames = wpfPaths.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => !wpfNames.Contains(Path.GetFileName(path))).Concat(wpfPaths)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("SchemaMembersFixture", [CSharpSyntaxTree.ParseText("""
            namespace Edges;
            using System.Windows;
            public class Base : System.Windows.Controls.Control
            {
                public string Caption { get; set; } = "";
                public int this[int index] => index;
                public static int Shared { get; set; }
                internal int Hidden { get; set; }
                public event System.EventHandler? Completed;
            }
            public class Derived : Base
            {
                public new string Caption { get; private set; } = "";
                public static void SetCaption(DependencyObject target, string value) { }
            }
            public class Attachments : Base
            {
                public static string GetBadge(DependencyObject target) => "";
                public static void SetBadge(DependencyObject target, string value) { }
                public static void SetBadge(DependencyObject target, string value, int extra) { }
                public static System.Collections.Generic.List<string> GetBehaviors(DependencyObject target) => new();
                public static void SetGeneric<T>(DependencyObject target, T value) { }
                public static readonly RoutedEvent PingEvent = null!;
                public static void AddPingHandler(DependencyObject target, RoutedEventHandler handler) { }
                public static void AddUnroutedHandler(DependencyObject target, RoutedEventHandler handler) { }
                public static void AddStringHandler(string target, RoutedEventHandler handler) { }
                public static readonly RoutedEvent StringEvent = null!;
            }
            public class MoreAttachments : Attachments
            {
                public static void SetBadge(UIElement target, object value) { }
                public static int GetCaption(DependencyObject target) => 0;
            }
            public class Overloaded : Attachments
            {
                public static readonly RoutedEvent PingEvent2 = null!;
                public static void AddPingHandler(UIElement target, RoutedEventHandler handler) { }
            }
            """, path: "Edges.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.DoesNotContain(compilation.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        return compilation;
    }
}
