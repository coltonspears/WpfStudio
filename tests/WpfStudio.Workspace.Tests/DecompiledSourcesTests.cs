using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Decompilation;

namespace WpfStudio.Workspace.Tests;

/// <summary>Decompiling types of assemblies the tests compile themselves, the cache those files are kept in, and finding implementations of reference assemblies.</summary>
public sealed class DecompiledSourcesTests : IDisposable
{
    private const string WidgetSource = """
        [assembly: System.Runtime.Versioning.TargetFramework(".NETCoreApp,Version=v10.0")]
        namespace Sample;
        public class Widget
        {
            public Widget(int size) { Size = size; }
            public int Size { get; }
            public int Grow(int by) => Size + by;
            public T Echo<T>(T value) => value;
            public System.Text.StringBuilder Describe() => new System.Text.StringBuilder().Append(Size);
            public class Part { public string Label = "part"; }
        }
        """;

    private static readonly IReadOnlyList<MetadataReference> PlatformReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static readonly string RuntimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-Decompiled-" + Guid.NewGuid().ToString("N"));
    private string CacheRoot => Path.Combine(_root, "cache");

    public void Dispose()
    {
        if (!Directory.Exists(_root)) return;
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException) { }
    }

    /// <summary>Compiles <paramref name="source"/> to <paramref name="relativePath"/> under the test folder, returning the file and the compilation.</summary>
    private (string Path, CSharpCompilation Compilation) Compile(string relativePath, string source, string assemblyName = "Sample")
    {
        var path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var compilation = CSharpCompilation.Create(assemblyName, [CSharpSyntaxTree.ParseText(source)], PlatformReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
        var result = compilation.Emit(path);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return (path, compilation);
    }

    private static string Id(CSharpCompilation compilation, Func<INamedTypeSymbol, ISymbol> pick) =>
        DocumentationCommentId.CreateDeclarationId(pick(compilation.GetTypeByMetadataName("Sample.Widget")!))!;

    private static DecompilationSource Locate(string path, string typeName = "Sample.Widget") =>
        TypeDecompiler.Locate(path, typeName, [RuntimeDirectory]) ?? throw new InvalidOperationException($"{typeName} not found in {path}");

    [Fact]
    public async Task DecompiledTypeHasBodiesAndThePositionsOfItsDeclarations()
    {
        var (path, compilation) = Compile("bin/Sample.dll", WidgetSource);
        var cache = new DecompiledSourceCache(CacheRoot);
        var file = await cache.GetOrCreateAsync(Locate(path), null, [RuntimeDirectory], CancellationToken.None);

        Assert.True(File.Exists(file.Path));
        Assert.True((File.GetAttributes(file.Path) & FileAttributes.ReadOnly) != 0);
        Assert.EndsWith("Widget [decompiled].cs", file.Path, StringComparison.Ordinal);
        Assert.StartsWith("// Sample, Version=0.0.0.0\n// " + path + "\n", file.Text, StringComparison.Ordinal);
        Assert.Contains("read-only", file.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("bodies are not available", file.Text, StringComparison.Ordinal);
        Assert.Contains("Size + by", file.Text, StringComparison.Ordinal);

        void At(string memberId, string name) => Assert.True(file.Text.AsSpan(file.OffsetOf(memberId)).StartsWith(name, StringComparison.Ordinal),
            $"{memberId} at {file.OffsetOf(memberId)}: {file.Text.Substring(file.OffsetOf(memberId), Math.Min(40, file.Text.Length - file.OffsetOf(memberId)))}");
        At(Id(compilation, type => type.GetMembers("Grow").Single()), "Grow(");
        At(Id(compilation, type => type.GetMembers("Size").Single()), "Size");
        At(Id(compilation, type => type.InstanceConstructors.Single()), "Widget(int size)");
        At(Id(compilation, type => type.GetTypeMembers("Part").Single()), "Part");
        At(Id(compilation, type => type.GetTypeMembers("Part").Single().GetMembers("Label").Single()), "Label");
        At(Id(compilation, type => type.GetMembers("Echo").Single()), "Echo<T>(");
        At(Id(compilation, type => type), "Widget");
        // A member the file does not declare falls back to its type.
        At("M:Sample.Widget.Missing", "Widget");
    }

    [Fact]
    public async Task GoToDefinitionInsideADecompiledFileFollowsItsNames()
    {
        var (path, _) = Compile("bin/Sample.dll", WidgetSource);
        var engine = new WorkspaceEngine();
        var cache = engine.DecompiledSources = new DecompiledSourceCache(CacheRoot);
        var file = await cache.GetOrCreateAsync(Locate(path), null, [RuntimeDirectory], CancellationToken.None);

        // A member declared in the same file is found in it, without decompiling anything.
        var use = file.Text.IndexOf("Size + by", StringComparison.Ordinal) + 1;
        var here = await engine.GetDecompiledSourceAsync(new(file.Path, use, 0, Decompile: false), CancellationToken.None);
        var location = Assert.Single(here.Locations);
        Assert.Equal(file.Path, location.Path);
        Assert.StartsWith("Size", file.Text[location.Start..], StringComparison.Ordinal);
        Assert.Equal(file.Text[..location.Start].Count(c => c == '\n') + 1, location.Line);

        // A type of another assembly is decompiled next, and says what it is before that is allowed.
        var builder = file.Text.IndexOf("StringBuilder", file.Text.IndexOf("Describe", StringComparison.Ordinal) - 40, StringComparison.Ordinal) + 2;
        var next = await engine.GetDecompiledSourceAsync(new(file.Path, builder, 0, Decompile: false), CancellationToken.None);
        Assert.True(next.Pending, next.Status);
        Assert.Equal("System.Text.StringBuilder", next.TypeName);
        Assert.Empty(next.Locations);
        Assert.Equal(1, cache.Decompilations);

        // The start of a line holds no name.
        var none = await engine.GetDecompiledSourceAsync(new(file.Path, 0, 0), CancellationToken.None);
        Assert.Empty(none.Locations);
        Assert.NotNull(none.Status);
    }

    [Fact]
    public async Task TypesWrittenAsKeywordsInADecompiledFileLeadToTheirTypes()
    {
        var (path, _) = Compile("bin/Sample.dll", WidgetSource);
        var engine = new WorkspaceEngine();
        var cache = engine.DecompiledSources = new DecompiledSourceCache(CacheRoot);
        var file = await cache.GetOrCreateAsync(Locate(path), null, [RuntimeDirectory], CancellationToken.None);

        async Task<DecompiledSourceResult> At(string marker, int into) =>
            await engine.GetDecompiledSourceAsync(new(file.Path, file.Text.IndexOf(marker, StringComparison.Ordinal) + into, 0, Decompile: false), CancellationToken.None);
        var integer = await At("public int Size", "public ".Length + 1);
        Assert.True(integer.Pending, integer.Status);
        Assert.Equal("System.Int32", integer.TypeName);
        var text = await At("public string Label", "public ".Length + 3);
        Assert.True(text.Pending, text.Status);
        Assert.Equal("System.String", text.TypeName);
        // A keyword that is not a type leads nowhere.
        var modifier = await At("public int Size", 2);
        Assert.False(modifier.Pending);
        Assert.Empty(modifier.Locations);
    }

    [Fact]
    public async Task AReferenceAssemblyWithoutImplementationIsDecompiledWithANote()
    {
        var (path, _) = Compile("ref-only/Sample.dll", "[assembly: System.Runtime.CompilerServices.ReferenceAssembly]\n" + WidgetSource);
        var source = Locate(path);
        Assert.False(source.BodiesAvailable);
        var file = await new DecompiledSourceCache(CacheRoot).GetOrCreateAsync(source, null, [RuntimeDirectory], CancellationToken.None);
        Assert.Contains("// Only a reference assembly was found for Sample, so method bodies are not available.", file.Text, StringComparison.Ordinal);
        Assert.False(file.Index.BodiesAvailable);
    }

    [Fact]
    public void ReferenceAssembliesLeadToTheirImplementations()
    {
        const string reference = "[assembly: System.Runtime.CompilerServices.ReferenceAssembly]\nnamespace Lib; public class Thing { }";
        const string implementation = "namespace Lib; public class Thing { public int Value() => 42; }";
        // A targeting pack and the shared runtime of the same installation.
        var (packed, _) = Compile("dotnet/packs/Fake.App.Ref/1.2.3/ref/net10.0/Lib.dll", reference, "Lib");
        var (shared, _) = Compile("dotnet/shared/Fake.App/1.2.3/Lib.dll", implementation, "Lib");
        Assert.Equal(shared, ImplementationAssemblies.Resolve(packed));
        // A package's reference and lib folders.
        var (packageRef, _) = Compile("packages/lib.package/2.0.0/ref/net10.0/Lib.dll", reference, "Lib");
        var (packageLib, _) = Compile("packages/lib.package/2.0.0/lib/net10.0/Lib.dll", implementation, "Lib");
        Assert.Equal(packageLib, ImplementationAssemblies.Resolve(packageRef));
        // A project's own reference assembly beside its output.
        var (projectRef, _) = Compile("project/obj/Debug/net10.0/ref/Lib.dll", reference, "Lib");
        var (projectOut, _) = Compile("project/obj/Debug/net10.0/Lib.dll", implementation, "Lib");
        Assert.Equal(projectOut, ImplementationAssemblies.Resolve(projectRef));
        // An implementation is itself; a reference with nothing to find is not found.
        Assert.Equal(shared, ImplementationAssemblies.Resolve(shared));
        var (alone, _) = Compile("alone/ref/net10.0/Lib.dll", reference, "Lib");
        Assert.Null(ImplementationAssemblies.Resolve(alone));
        Assert.True(ImplementationAssemblies.IsReferenceAssembly(alone));
        Assert.False(ImplementationAssemblies.IsReferenceAssembly(shared));
    }

    [Fact]
    public void APackagesWindowsRuntimeAssetIsPreferredToItsGenericLibrary()
    {
        const string reference = "[assembly: System.Runtime.CompilerServices.ReferenceAssembly]\nnamespace Lib; public class Thing { }";
        const string generic = "namespace Lib; public class Thing { public int Value() => throw new System.PlatformNotSupportedException(); }";
        const string windows = "namespace Lib; public class Thing { public int Value() => 42; }";
        // The compile asset is the generic library itself, with a Windows asset that replaces it at run time.
        var (libOnly, _) = Compile("packages/one/1.0.0/lib/net10.0/Lib.dll", generic, "Lib");
        Compile("packages/one/1.0.0/runtimes/unix/lib/net10.0/Lib.dll", generic, "Lib");
        var (oneWindows, _) = Compile("packages/one/1.0.0/runtimes/win/lib/net10.0/Lib.dll", windows, "Lib");
        Assert.Equal(oneWindows, ImplementationAssemblies.Resolve(libOnly));
        // A reference assembly with a generic library and a Windows asset for another framework.
        var (refOnly, _) = Compile("packages/two/1.0.0/ref/net10.0/Lib.dll", reference, "Lib");
        Compile("packages/two/1.0.0/lib/net10.0/Lib.dll", generic, "Lib");
        Compile("packages/two/1.0.0/runtimes/win-arm64/lib/net8.0/Lib.dll", windows, "Lib");
        var (twoWindows, _) = Compile("packages/two/1.0.0/runtimes/win/lib/net8.0/Lib.dll", windows, "Lib");
        Compile("packages/two/1.0.0/runtimes/win/lib/netstandard2.0/Lib.dll", generic, "Lib");
        Assert.Equal(twoWindows, ImplementationAssemblies.Resolve(refOnly));
        // Only other operating systems' assets: the generic library stays.
        var (three, _) = Compile("packages/three/1.0.0/lib/net10.0/Lib.dll", generic, "Lib");
        Compile("packages/three/1.0.0/runtimes/linux/lib/net10.0/Lib.dll", windows, "Lib");
        Assert.Equal(three, ImplementationAssemblies.Resolve(three));
    }

    [Fact]
    public async Task ASecondRequestUsesTheCachedFile()
    {
        var (path, _) = Compile("bin/Sample.dll", WidgetSource);
        var cache = new DecompiledSourceCache(CacheRoot);
        var first = await cache.GetOrCreateAsync(Locate(path), "/projects/App.csproj", [RuntimeDirectory], CancellationToken.None);
        var second = await cache.GetOrCreateAsync(Locate(path), "/projects/App.csproj", [RuntimeDirectory], CancellationToken.None);
        Assert.Equal(1, cache.Decompilations);
        Assert.Equal(first.Path, second.Path);
        Assert.Equal(first.Text, second.Text);
        // Another worker, after a restart, finds it on disk.
        var restarted = new DecompiledSourceCache(CacheRoot);
        var found = restarted.TryGet(Locate(path));
        Assert.NotNull(found);
        Assert.Equal("/projects/App.csproj", found.Index.ProjectPath);
        Assert.Equal(0, restarted.Decompilations);
    }

    [Fact]
    public async Task ARebuiltAssemblyIsDecompiledAgainUnderItsNewModuleId()
    {
        var (path, _) = Compile("v1/Sample.dll", WidgetSource);
        var before = Locate(path);
        var (changed, _) = Compile("v2/Sample.dll", WidgetSource.Replace("Size + by", "Size + by + 1", StringComparison.Ordinal));
        var after = Locate(changed);
        Assert.Equal(before.Version, after.Version);
        Assert.NotEqual(before.Mvid, after.Mvid);
        var cache = new DecompiledSourceCache(CacheRoot);
        Assert.NotEqual(cache.PathFor(before), cache.PathFor(after));
        Assert.Contains(after.Mvid.ToString("N"), cache.PathFor(after), StringComparison.Ordinal);
        await cache.GetOrCreateAsync(before, null, [RuntimeDirectory], CancellationToken.None);
        var file = await cache.GetOrCreateAsync(after, null, [RuntimeDirectory], CancellationToken.None);
        Assert.Equal(2, cache.Decompilations);
        Assert.Contains("Size + by + 1", file.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellingLeavesNothingInTheCache()
    {
        var (path, _) = Compile("bin/Sample.dll", WidgetSource);
        var cache = new DecompiledSourceCache(CacheRoot);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetOrCreateAsync(Locate(path), null, [RuntimeDirectory], new CancellationToken(true)));
        // Cancelled after the decompiler finished: the file is still not written.
        using var cancellation = new CancellationTokenSource();
        cache.BeforeWrite = cancellation.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetOrCreateAsync(Locate(path), null, [RuntimeDirectory], cancellation.Token));
        Assert.Equal(1, cache.Decompilations);
        Assert.False(Directory.Exists(CacheRoot) && Directory.EnumerateFiles(CacheRoot, "*", SearchOption.AllDirectories).Any());
        Assert.Null(cache.TryGet(Locate(path)));
    }

    [Fact]
    public async Task TheLeastRecentlyUsedTypesGoWhenTheCacheIsFull()
    {
        var (path, _) = Compile("bin/Sample.dll", WidgetSource);
        var cache = new DecompiledSourceCache(CacheRoot);
        var widget = await cache.GetOrCreateAsync(Locate(path), null, [RuntimeDirectory], CancellationToken.None);
        cache.Capacity = 1;
        // Using a cached type writes nothing, so nothing is trimmed.
        Assert.Equal(widget.Path, (await cache.GetOrCreateAsync(Locate(path), null, [RuntimeDirectory], CancellationToken.None)).Path);
        Assert.True(File.Exists(widget.Path));
        var (other, _) = Compile("other/Other.dll", "[assembly: System.Runtime.Versioning.TargetFramework(\".NETCoreApp,Version=v10.0\")]\nnamespace Other; public class Gadget { }", "Other");
        var gadget = await cache.GetOrCreateAsync(Locate(other, "Other.Gadget"), null, [RuntimeDirectory], CancellationToken.None);
        Assert.True(File.Exists(gadget.Path));
        Assert.False(File.Exists(widget.Path));
        Assert.False(Directory.Exists(Path.Combine(CacheRoot, "Sample")));
    }
}
