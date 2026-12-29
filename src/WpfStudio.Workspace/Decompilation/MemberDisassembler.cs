using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.DebugInfo;
using ICSharpCode.Decompiler.Disassembler;
using ICSharpCode.Decompiler.Metadata;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using SequencePoint = ICSharpCode.Decompiler.DebugInfo.SequencePoint;

namespace WpfStudio.Workspace.Decompilation;

/// <summary>An assembly to read instructions from: its bytes, its portable symbols when there are any, and what it refers to.</summary>
internal sealed record CompiledImage(string Name, ImmutableArray<byte> Assembly, ImmutableArray<byte> Symbols, IReadOnlyList<MetadataReference> References);

/// <summary>Where a member is written. The compiler moves lambdas, iterators and async methods elsewhere, and only their lines say whose they are.</summary>
internal sealed record WrittenAt(string Path, SourceText Text, LinePositionSpan Lines);

/// <summary>Writes one type or member of an assembly as IL, with the line of code each group of instructions comes from.</summary>
internal static partial class MemberDisassembler
{
    /// <summary>The IL of the type or member with this documentation id in a top-level type, or null when the assembly has none.</summary>
    public static string? Disassemble(CompiledImage image, string topLevelType, string id, WrittenAt? written, CancellationToken cancellationToken)
    {
        var reference = MetadataReference.CreateFromImage(image.Assembly);
        var compilation = CSharpCompilation.Create("il", references: [.. image.References, reference],
            options: new(OutputKind.DynamicallyLinkedLibrary, metadataImportOptions: MetadataImportOptions.All));
        if ((compilation.GetAssemblyOrModuleSymbol(reference) as IAssemblySymbol)?.GetTypeByMetadataName(topLevelType) is not { } type || Find(type, id) is not { } found) return null;

        using var file = new PEFile(image.Name, new MemoryStream([.. image.Assembly]), PEStreamOptions.PrefetchEntireImage);
        using var symbols = image.Symbols.IsDefaultOrEmpty ? null : MetadataReaderProvider.FromPortablePdbImage(image.Symbols);
        var lines = symbols is null ? null : new SourceLines(symbols.GetMetadataReader());
        using var text = new StringWriter { NewLine = "\n" };
        var disassembler = new ReflectionDisassembler(new PlainTextOutput(text), cancellationToken)
        {
            DetectControlStructure = true,
            DebugInfo = lines,
            ShowSequencePoints = lines is not null,
        };
        Write(disassembler, file, found);
        if (lines is not null && written is not null && found is not INamedTypeSymbol)
            foreach (var generated in GeneratedMethods(found.ContainingType).Where(method => lines.IsWithin(Method(method), written)))
            {
                text.Write($"\n// {generated.ContainingType.Name}.{generated.Name}, which the compiler makes for it\n");
                disassembler.DisassembleMethod(file, Method(generated));
            }
        return WithSource(text.ToString(), written);
    }

    private static void Write(ReflectionDisassembler disassembler, PEFile file, ISymbol symbol)
    {
        var handle = MetadataTokens.EntityHandle(symbol.MetadataToken);
        switch (symbol)
        {
            case INamedTypeSymbol:
                disassembler.DisassembleType(file, (TypeDefinitionHandle)handle);
                break;
            case IMethodSymbol:
                disassembler.DisassembleMethod(file, (MethodDefinitionHandle)handle);
                break;
            case IFieldSymbol:
                disassembler.DisassembleField(file, (FieldDefinitionHandle)handle);
                break;
            case IPropertySymbol property:
                disassembler.DisassembleProperty(file, (PropertyDefinitionHandle)handle);
                WriteAccessors(property.GetMethod, property.SetMethod);
                break;
            case IEventSymbol @event:
                disassembler.DisassembleEvent(file, (EventDefinitionHandle)handle);
                WriteAccessors(@event.AddMethod, @event.RemoveMethod);
                break;
        }

        void WriteAccessors(params IEnumerable<IMethodSymbol?> accessors)
        {
            foreach (var accessor in accessors.OfType<IMethodSymbol>()) disassembler.DisassembleMethod(file, Method(accessor));
        }
    }

    private static MethodDefinitionHandle Method(IMethodSymbol method) => (MethodDefinitionHandle)MetadataTokens.EntityHandle(method.MetadataToken);

    private static ISymbol? Find(INamedTypeSymbol type, string id)
    {
        if (Matches(type, id)) return type;
        foreach (var member in type.GetMembers())
            if (member is INamedTypeSymbol nested ? Find(nested, id) is { } found : Matches(member, id) && (found = member) is not null) return found;
        return null;
    }

    private static bool Matches(ISymbol symbol, string id) =>
        DocumentationCommentId.CreateDeclarationId(symbol) is { } own && string.Equals(DecompiledFile.WithoutReturnType(own), DecompiledFile.WithoutReturnType(id), StringComparison.Ordinal);

    /// <summary>The methods the compiler adds for lambdas, local functions, iterators and async methods, in a type and in the types it nests there for them.</summary>
    private static IEnumerable<IMethodSymbol> GeneratedMethods(INamedTypeSymbol type)
    {
        // The constructor every struct has without being told has no place in the assembly.
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>().Where(method => method.MetadataToken != 0))
            if (IsGenerated(type) || IsGenerated(method)) yield return method;
        foreach (var nested in type.GetTypeMembers().Where(IsGenerated))
            foreach (var method in GeneratedMethods(nested)) yield return method;
    }

    private static bool IsGenerated(ISymbol symbol) => symbol.Name.StartsWith('<');

    /// <summary>
    /// Puts the code itself where the disassembler names its place. Notes without a line are left out, and where in the file a method begins.
    /// </summary>
    private static string WithSource(string text, WrittenAt? written) => SequencePointLine().Replace(text, match =>
    {
        if (!match.Groups["line"].Success) return "";
        int line = int.Parse(match.Groups["line"].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
        var path = match.Groups["path"].Value;
        var code = written is not null && string.Equals(path, written.Path, StringComparison.OrdinalIgnoreCase) && line <= written.Text.Lines.Count
            ? written.Text.Lines[line - 1].ToString().Trim()
            : Path.GetFileName(path);
        return $"{match.Groups["indent"].Value}// {line}: {code}\n";
    });

    [GeneratedRegex(@"^(?<indent>[ \t]*)// sequence point: (?:\(line (?<line>\d+), col \d+\) to \(line \d+, col \d+\) in (?<path>[^\n]*)|[^\n]*)\n|^[ \t]*// (?:Method begins at RVA|Header size:)[^\n]*\n", RegexOptions.Multiline)]
    private static partial Regex SequencePointLine();

    /// <summary>The lines and the names of locals, out of a portable symbol file.</summary>
    private sealed class SourceLines(MetadataReader reader) : IDebugInfoProvider
    {
        public string Description => "Portable symbols";
        public string SourceFileName => "";

        public bool IsWithin(MethodDefinitionHandle method, WrittenAt written) => GetSequencePoints(method).Any(point => !point.IsHidden
            && string.Equals(point.DocumentUrl, written.Path, StringComparison.OrdinalIgnoreCase)
            && point.StartLine - 1 >= written.Lines.Start.Line && point.EndLine - 1 <= written.Lines.End.Line);

        public IList<SequencePoint> GetSequencePoints(MethodDefinitionHandle method)
        {
            var information = reader.GetMethodDebugInformation(method);
            if (information.SequencePointsBlob.IsNil) return [];
            return [.. information.GetSequencePoints().Select(point => new SequencePoint
            {
                Offset = point.Offset,
                StartLine = point.StartLine,
                StartColumn = point.StartColumn,
                EndLine = point.EndLine,
                EndColumn = point.EndColumn,
                DocumentUrl = point.Document.IsNil ? "" : reader.GetString(reader.GetDocument(point.Document).Name),
            })];
        }

        public IList<Variable> GetVariables(MethodDefinitionHandle method) =>
        [
            .. from scope in reader.GetLocalScopes(method)
               from handle in reader.GetLocalScope(scope).GetLocalVariables()
               let variable = reader.GetLocalVariable(handle)
               select new Variable(variable.Index, reader.GetString(variable.Name)),
        ];

        public bool TryGetName(MethodDefinitionHandle method, int index, [NotNullWhen(true)] out string? name)
        {
            name = GetVariables(method).FirstOrDefault(variable => variable.Index == index).Name;
            return name is not null;
        }

        public bool TryGetExtraTypeInfo(MethodDefinitionHandle method, int index, out PdbExtraTypeInfo extraTypeInfo)
        {
            extraTypeInfo = default;
            return false;
        }
    }
}
