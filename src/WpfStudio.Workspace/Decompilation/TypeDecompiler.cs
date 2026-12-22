using System.Collections.Concurrent;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.OutputVisitor;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Documentation;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;

namespace WpfStudio.Workspace.Decompilation;

/// <summary>
/// The assembly a top-level type is decompiled from: the implementation that declares it, after following the reference
/// assembly to its implementation and type forwarders to the assembly they forward to (<c>System.Runtime</c>'s
/// <c>System.String</c> lives in <c>System.Private.CoreLib</c>). <paramref name="BodiesAvailable"/> is false when only a
/// reference assembly was found, whose methods have no code.
/// </summary>
internal sealed record DecompilationSource(string AssemblyPath, string AssemblyName, Version Version, Guid Mvid, string TypeName, bool BodiesAvailable);

/// <summary>A type or member used in decompiled code: its documentation id, its top-level type and the assembly that declares it.</summary>
internal sealed record DecompiledSymbol(string Id, string TypeName, string AssemblyPath);

/// <summary>
/// Decompiled text of one top-level type. <paramref name="Declarations"/> maps the documentation id of each type and member
/// declared in it to the offset of its name; <paramref name="References"/> holds, for each name in the code that stands for a
/// type or member, its start, length and index into <paramref name="Symbols"/>, three numbers each.
/// </summary>
internal sealed record DecompiledType(string Text, IReadOnlyDictionary<string, int> Declarations, IReadOnlyList<DecompiledSymbol> Symbols, IReadOnlyList<int> References);

/// <summary>Decompiles one top-level type of an assembly to C# with ICSharpCode.Decompiler, recording where each declaration and use is.</summary>
internal static class TypeDecompiler
{
    private const int MaximumForwards = 8;

    /// <summary>
    /// The assembly that declares <paramref name="typeName"/> (a reflection name such as <c>System.Collections.Generic.List`1</c>), starting
    /// from a reference of the project. Null when the type is in none of them.
    /// </summary>
    public static DecompilationSource? Locate(string referencePath, string typeName, IEnumerable<string> searchDirectories)
    {
        // Every Go to definition into an assembly asks this before anything else, so the answer is kept while the reference is unchanged.
        var key = (Path.GetFullPath(referencePath), File.GetLastWriteTimeUtc(referencePath), typeName);
        if (Located.TryGetValue(key, out var known) && (known is null || File.GetLastWriteTimeUtc(known.Source.AssemblyPath) == known.Written)) return known?.Source;
        var source = Find(referencePath, typeName, searchDirectories);
        if (Located.Count > 4096) Located.Clear();
        Located[key] = source is null ? null : new(source, File.GetLastWriteTimeUtc(source.AssemblyPath));
        return source;
    }

    private sealed record LocatedSource(DecompilationSource Source, DateTime Written);
    private static readonly ConcurrentDictionary<(string Path, DateTime Written, string Type), LocatedSource?> Located = new();

    private static DecompilationSource? Find(string referencePath, string typeName, IEnumerable<string> searchDirectories)
    {
        var implementation = ImplementationAssemblies.Resolve(referencePath);
        var path = implementation ?? Path.GetFullPath(referencePath);
        var name = new FullTypeName(typeName);
        for (int forwards = 0; forwards < MaximumForwards; forwards++)
        {
            using var file = Open(path, PEStreamOptions.PrefetchMetadata);
            if (!file.GetTypeDefinition(name.TopLevelTypeName).IsNil)
            {
                var reader = file.Metadata;
                var assembly = reader.GetAssemblyDefinition();
                return new(path, reader.GetString(assembly.Name), assembly.Version, reader.GetGuid(reader.GetModuleDefinition().Mvid), typeName,
                    !ImplementationAssemblies.IsReferenceAssembly(path));
            }
            var forwarder = file.GetTypeForwarder(name);
            if (forwarder.IsNil || file.Metadata.GetExportedType(forwarder).Implementation is not { Kind: HandleKind.AssemblyReference } target) return null;
            var resolver = Resolver(path, file, searchDirectories);
            if (resolver.FindAssemblyFile(new ICSharpCode.Decompiler.Metadata.AssemblyReference(file, (AssemblyReferenceHandle)target, false)) is not { } next) return null;
            path = ImplementationAssemblies.Resolve(next) ?? next;
        }
        return null;
    }

    /// <summary>Decompiles the type. Cancellation is checked between members, so a large type stops soon after it is asked to.</summary>
    public static DecompiledType Decompile(DecompilationSource source, IEnumerable<string> searchDirectories, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var file = Open(source.AssemblyPath);
        var settings = new DecompilerSettings(LanguageVersion.Latest) { ThrowOnAssemblyResolveErrors = false };
        var decompiler = new CSharpDecompiler(file, Resolver(source.AssemblyPath, file, searchDirectories), settings) { CancellationToken = cancellationToken };
        var tree = decompiler.DecompileType(new FullTypeName(source.TypeName));
        cancellationToken.ThrowIfCancellationRequested();
        using var text = new StringWriter { NewLine = "\n" };
        var recorder = new PositionRecorder(TokenWriter.Create(text, "    "), text.GetStringBuilder());
        tree.AcceptVisitor(new CSharpOutputVisitor(recorder, settings.CSharpFormattingOptions));
        var output = text.ToString();
        // A declaration found only by where it starts may begin with the indentation written ahead of it.
        var declarations = recorder.Declarations.ToDictionary(pair => pair.Key, pair => Skip(output, pair.Value), StringComparer.Ordinal);
        return new(output, declarations, recorder.Symbols, recorder.References);
    }

    private static int Skip(string text, int offset)
    {
        while (offset < text.Length && char.IsWhiteSpace(text[offset])) offset++;
        return offset;
    }

    // Read whole and closed at once: a referenced assembly in a project's output folder must stay free for the next build.
    private static PEFile Open(string path, PEStreamOptions options = PEStreamOptions.PrefetchEntireImage) => new(path, options, MetadataReaderOptions.None);

    private static UniversalAssemblyResolver Resolver(string path, MetadataFile file, IEnumerable<string> searchDirectories)
    {
        var resolver = new UniversalAssemblyResolver(path, false, file.DetectTargetFrameworkId(), null, PEStreamOptions.PrefetchEntireImage, MetadataReaderOptions.None);
        foreach (var directory in searchDirectories.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)) resolver.AddSearchDirectory(directory);
        return resolver;
    }

    /// <summary>
    /// Writes tokens through to the text and notes, as each name is written, which declaration or which used type or member it is.
    /// The node being written is the innermost one started and not yet ended, as ILSpy's own hyperlinking finds it.
    /// </summary>
    private sealed class PositionRecorder(TokenWriter inner, System.Text.StringBuilder written) : DecoratingTokenWriter(inner)
    {
        private readonly Stack<AstNode> _nodes = new();
        private readonly Dictionary<EntityDeclaration, int> _starts = [];
        private readonly Dictionary<DecompiledSymbol, int> _indexes = [];
        public Dictionary<string, int> Declarations { get; } = new(StringComparer.Ordinal);
        public List<DecompiledSymbol> Symbols { get; } = [];
        public List<int> References { get; } = [];

        public override void StartNode(AstNode node)
        {
            _nodes.Push(node);
            if (node is EntityDeclaration declaration) _starts[declaration] = written.Length;
            base.StartNode(node);
        }

        public override void EndNode(AstNode node)
        {
            base.EndNode(node);
            _nodes.Pop();
            // Indexers and operators have no name of their own: their declaration starts where they do.
            if (node is EntityDeclaration declaration && _starts.Remove(declaration, out var start) && IdOf(declaration.GetSymbol()) is { } id) Declarations.TryAdd(id, start);
        }

        public override void WriteIdentifier(Identifier identifier)
        {
            base.WriteIdentifier(identifier);
            if (_nodes.Count == 0) return;
            int start = written.Length - identifier.Name.Length, length = identifier.Name.Length;
            var node = _nodes.Peek();
            // The first name written directly inside a declaration is the name it declares; a field's or event's is in its variable.
            if (node is EntityDeclaration declaration)
            {
                if (IdOf(declaration.GetSymbol()) is { } id && !Declarations.ContainsKey(id))
                {
                    Declarations[id] = start;
                    return;
                }
            }
            else if (node is VariableInitializer { Parent: FieldDeclaration or EventDeclaration } variable && IdOf(variable.GetSymbol() ?? variable.Parent!.GetSymbol()) is { } id)
            {
                Declarations.TryAdd(id, start);
                return;
            }
            var symbol = node.GetSymbol();
            if (symbol is null && node.Parent is InvocationExpression invocation && invocation.Target == node) symbol = invocation.GetSymbol();
            if (node is AstType && node.Parent is ObjectCreateExpression creation && creation.Type == node) symbol = creation.GetSymbol() ?? symbol;
            Record(start, length, symbol);
        }

        /// <summary>
        /// A type written as its C# keyword (<c>string</c>, <c>int</c>, <c>object</c>) is a <see cref="PrimitiveType"/> node, not an identifier.
        /// Only that node is recorded, with the type it resolved to; other keywords, and <c>dynamic</c>, which has no definition, are not.
        /// </summary>
        public override void WritePrimitiveType(string type)
        {
            base.WritePrimitiveType(type);
            if (_nodes.Count > 0 && _nodes.Peek() is PrimitiveType primitive && primitive.Keyword == type)
                Record(written.Length - type.Length, type.Length, primitive.GetSymbol()?.GetDefinition());
        }

        private void Record(int start, int length, ISymbol? symbol)
        {
            if (Describe(symbol) is not { } used) return;
            if (!_indexes.TryGetValue(used, out var index))
            {
                index = Symbols.Count;
                Symbols.Add(used);
                _indexes[used] = index;
            }
            References.Add(start);
            References.Add(length);
            References.Add(index);
        }

        private static string? IdOf(ISymbol? symbol) => symbol switch
        {
            IMember member => IdStringProvider.GetIdString(member.MemberDefinition),
            ITypeDefinition type => IdStringProvider.GetIdString(type),
            _ => null
        };

        private static DecompiledSymbol? Describe(ISymbol? symbol)
        {
            IEntity? entity = symbol switch
            {
                IMember member => member.MemberDefinition,
                IType type => type.GetDefinition(),
                _ => null
            };
            if (entity is null) return null;
            var top = entity as ITypeDefinition ?? entity.DeclaringTypeDefinition;
            while (top?.DeclaringTypeDefinition is { } outer) top = outer;
            if (top?.ParentModule?.MetadataFile?.FileName is not { Length: > 0 } assembly) return null;
            return new(IdStringProvider.GetIdString(entity), top.ReflectionName, assembly);
        }
    }
}
