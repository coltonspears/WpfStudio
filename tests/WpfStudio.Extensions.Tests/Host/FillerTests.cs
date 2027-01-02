using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Tests.Host;

public sealed class FillerTests : IDisposable
{
    private const string VisualStudio = """
        using System;
        using System.Collections.Generic;
        namespace Microsoft.VisualStudio.Absent;
        public interface IAbsent : IDisposable { string Name { get; } Dictionary<string, int[]> Count<T>(T item, ref Mode mode); }
        public interface IAbsent<T> { T Value { get; } }
        public enum Mode { Plain, Fancy }
        public struct Spot { public int X; public int Y; }
        public class Window { public virtual string Title => ""; public static Window Current => null; public class Part { } }
        public static class Tools { public static Mode Best(string name, int[,] grid) => Mode.Plain; }
        public sealed class TagAttribute : Attribute { public TagAttribute(string name, Type type) { } public string Text { get; set; } public Mode Mode { get; set; } public int Order; }
        """;

    private const string Extension = """
        using System;
        using System.Collections.Generic;
        using Microsoft.VisualStudio.Absent;
        namespace Sample;
        [Tag("one", typeof(string), Text = "two", Mode = Mode.Fancy, Order = 3)]
        public class Commands { public string Run() => "ran"; }
        [Tag("none", null)]
        public class Implementation : IAbsent, IAbsent<int>
        {
            string IAbsent.Name => "explicit";
            public Dictionary<string, int[]> Count<T>(T item, ref Mode mode) => null;
            public int Value => 4;
            public void Dispose() { }
        }
        public class Dialog : Window { public override string Title => "own"; public void Show() { } }
        public static class Uses
        {
            public static int Sum() { var spot = new Spot { X = 2, Y = 3 }; return spot.X + spot.Y; }
            public static string Choose() { var mode = Mode.Fancy; return ((int)mode).ToString(); }
            public static object Ask() => Tools.Best("name", new int[1, 1]);
            public static object Part() => new Window.Part();
            public static object Current() => Window.Current;
            public static string NameOf(IAbsent absent) => absent.Name;
        }
        """;

    private const string OlderContracts = """
        namespace System.Runtime.CompilerServices { public static class IsExternalInit { } }
        namespace Microsoft.VisualStudio.Extensibility { public sealed record ExtensionConfiguration { public bool RequiresInProcessHosting { get; init; } } }
        """;

    private const string OlderExtension = """
        using Microsoft.VisualStudio.Extensibility;
        namespace Sample;
        public static class Uses { public static object Configure() => new ExtensionConfiguration { RequiresInProcessHosting = true }.RequiresInProcessHosting; }
        """;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("wpfstudio-fillers-");

    private static IReadOnlyList<MetadataReference> Platform { get; } =
    [
        .. (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator)
            .Where(file => file.Contains("Microsoft.NETCore.App", StringComparison.Ordinal))
            .Select(file => MetadataReference.CreateFromFile(file))
    ];

    /// <inheritdoc/>
    public void Dispose()
    {
        try
        {
            _folder.Delete(recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // Windows holds the library that was loaded until the test run ends.
        }
    }

    [Fact]
    public void FindFillsInMissingTypesSoThatTheOthersCanBeListed()
    {
        var types = Load().GetTypes().Select(type => type.Name);

        Assert.Contains("Commands", types);
        Assert.Contains("Dialog", types);
    }

    [Theory]
    [InlineData("Sum", 5)]
    [InlineData("Choose", "1")]
    public void FilledValueTypesHoldTheirValues(string method, object expected) => Assert.Equal(expected, Call(Load(), method));

    [Fact]
    public void FilledInterfaceIsReachedThroughItsImplementation()
    {
        var library = Load();

        Assert.Equal("explicit", Call(library, "NameOf", Activator.CreateInstance(TypeIn(library, "Sample.Implementation"))));
    }

    [Theory]
    [InlineData("Ask", "Microsoft.VisualStudio.Absent.Tools")]
    [InlineData("Part", "Microsoft.VisualStudio.Absent.Window+Part")]
    [InlineData("Current", "Microsoft.VisualStudio.Absent.Window")]
    public void FilledMemberSaysWhatIsMissing(string method, string type)
    {
        var library = Load();

        var error = Assert.Throws<NotSupportedException>(() => Call(library, method));

        Assert.Equal($"WpfStudio doesn't have {type} yet.", error.Message);
    }

    [Fact]
    public void ClassOfAFilledBaseCannotBeMade()
    {
        var dialog = TypeIn(Load(), "Sample.Dialog");

        var error = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(dialog));

        Assert.IsType<NotSupportedException>(error.InnerException);
    }

    [Theory]
    [InlineData("Sample.Commands")]
    [InlineData("Sample.Implementation")]
    public void FilledAttributeCanBeRead(string type)
    {
        var attribute = Assert.Single(TypeIn(Load(), type).GetCustomAttributes());

        Assert.Equal("TagAttribute", attribute.GetType().Name);
    }

    [Fact]
    public void SharedLibraryIsFilledUpToo()
    {
        var standIns = new StandInAssemblies();
        var assemblies = new ExtensionAssemblies(standIns);
        var contexts = new[] { "first", "second" }
            .Select(name =>
            {
                var folder = _folder.CreateSubdirectory(name);
                File.WriteAllBytes(Path.Combine(folder.FullName, "Shared.dll"), CompileExtension("Shared", new ResourceDescription("Shared.g.resources", () => new MemoryStream(), isPublic: true)));

                return assemblies.Add(new ExtensionIndex { Manifest = new VsixManifest { Id = name, Version = "1.0", DisplayName = name } }, folder.FullName);
            })
            .ToList();

        var libraries = contexts.Select(context => context.LoadOwn("Shared")).ToList();

        Assert.Same(libraries[0], libraries[1]);
        Assert.Null(Owners.Of(libraries[0]));
        Assert.Equal(5, Call(libraries[0], "Sum"));
    }

    [Fact]
    public void InitPropertyCanBeSetByALibraryForDotNetFramework()
    {
        var contracts = Compile("Microsoft.VisualStudio.Extensibility.Contracts", OlderContracts, Platform);
        File.WriteAllBytes(Path.Combine(_folder.FullName, "Older.dll"), Compile("Older", OlderExtension, [.. Platform, MetadataReference.CreateFromImage(contracts)]));

        Assert.Equal(true, Call(LoadOwn("Older"), "Configure"));
    }

    [Fact]
    public void FillUpLeavesCompleteExtensionsAlone()
    {
        var library = Path.Combine(_folder.FullName, "Whole.dll");
        File.WriteAllBytes(library, SampleExtension.Compile("Whole", "public class Whole : Microsoft.VisualStudio.Shell.AsyncPackage { }"));

        Assert.Empty(new StandInAssemblies().FillUp([library]));
    }

    private static Type TypeIn(Assembly library, string name) =>
        library.GetType(name) ?? throw new InvalidOperationException($"The sample library has no {name}.");

    private static object? Call(Assembly library, string method, params object?[] arguments)
    {
        var called = TypeIn(library, "Sample.Uses").GetMethod(method) ?? throw new InvalidOperationException($"The sample library has no {method}.");

        return called.Invoke(null, BindingFlags.DoNotWrapExceptions, null, arguments, null);
    }

    private Assembly Load()
    {
        File.WriteAllBytes(Path.Combine(_folder.FullName, "Filled.dll"), CompileExtension("Filled"));

        return LoadOwn("Filled");
    }

    private Assembly LoadOwn(string library)
    {
        var standIns = new StandInAssemblies();

        return new ExtensionLoadContext("filled", "Filled", [_folder.FullName], standIns, new ExtensionAssemblies(standIns)).LoadOwn(library);
    }

    private static byte[] CompileExtension(string name, params ResourceDescription[] resources)
    {
        var absent = Compile("Microsoft.VisualStudio.Absent", VisualStudio, Platform);

        return Compile(name, Extension, [.. Platform, MetadataReference.CreateFromImage(absent)], resources);
    }

    private static byte[] Compile(string name, string source, IEnumerable<MetadataReference> references, params ResourceDescription[] resources)
    {
        using var library = new MemoryStream();
        var result = CSharpCompilation
            .Create(name, [CSharpSyntaxTree.ParseText(source)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .Emit(library, manifestResources: resources);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        return library.ToArray();
    }
}
