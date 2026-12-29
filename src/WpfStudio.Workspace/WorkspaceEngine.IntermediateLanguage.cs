using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Decompilation;

namespace WpfStudio.Workspace;

/// <summary>
/// The IL of the member at the caret. For code of the solution the project is compiled in memory, as it stands in the editors, so
/// nothing has to be built or saved first; for a decompiled file it is read from the assembly that file was made of.
/// </summary>
public sealed partial class WorkspaceEngine
{
    /// <summary>The last project compiled: the next member of it needs no second compilation while nothing is edited.</summary>
    private (WeakReference<Compilation> Compilation, CompiledImage Image)? _compiled;

    public async Task<IntermediateLanguageResult> GetIntermediateLanguageAsync(IntermediateLanguageRequest request, CancellationToken cancellationToken)
    {
        var path = Path.GetFullPath(request.Path);
        if (DecompiledSources.Contains(path)) return await OfDecompiledFileAsync(path, request.Position, cancellationToken).ConfigureAwait(false);
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = await GetNavigationDocumentAsync(path, request.Version, cancellationToken).ConfigureAwait(false);
        if (await DeclarationAroundAsync(document, request.Position, cancellationToken).ConfigureAwait(false) is not (var symbol, var span)
            || DocumentationCommentId.CreateDeclarationId(symbol) is not { } id)
            return new(null, "Place the caret in a member or on a type to see its IL.");

        var compilation = await document.Project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
        if (compilation is null) return new(null, "This file is not compiled, so there is no IL to show.");
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var (image, error) = await Task.Run(() => Compile(compilation, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (image is null) return new(null, $"{document.Project.AssemblyName} does not compile, so there is no IL to show. {error}");

        var written = new WrittenAt(document.FilePath ?? path, text, text.Lines.GetLinePositionSpan(span));
        var display = symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);
        var configuration = compilation.Options.OptimizationLevel == OptimizationLevel.Release ? "optimized" : "not optimized";
        return await WriteAsync(image, TopLevelTypeName(symbol), id, written, NameOf(symbol),
            $"// {display}\n// {document.Project.AssemblyName}, compiled from the code in the editor, {configuration}.\n\n", display, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IntermediateLanguageResult> OfDecompiledFileAsync(string path, int position, CancellationToken cancellationToken)
    {
        if (DecompiledSources.TryRead(path) is not { } file) return new(null, "This decompiled file is no longer in the cache. Go to the definition again from your own code.");
        if (!file.Index.BodiesAvailable) return new(null, $"Only a reference assembly was found for {file.Index.AssemblyName}, and its methods have no code.");
        // The declaration whose name is the last one before the caret, else the type itself.
        var id = file.Index.Declarations.Where(pair => pair.Value <= position).OrderByDescending(pair => pair.Value).Select(pair => pair.Key).FirstOrDefault()
            ?? "T:" + file.Index.TypeName.Replace('+', '.');
        var assembly = await File.ReadAllBytesAsync(file.Index.AssemblyPath, cancellationToken).ConfigureAwait(false);
        var image = new CompiledImage(file.Index.AssemblyName, ImmutableCollectionsMarshal.AsImmutableArray(assembly), default, []);
        var display = id[2..];
        var name = display.Split('(')[0];
        return await WriteAsync(image, file.Index.TypeName, id, null, name[(name.LastIndexOf('.') + 1)..],
            $"// {display}\n// {file.Index.AssemblyName}, Version={file.Index.Version}\n// {file.Index.AssemblyPath}\n\n", display, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IntermediateLanguageResult> WriteAsync(CompiledImage image, string topLevelType, string id, WrittenAt? written, string name, string header, string display,
        CancellationToken cancellationToken)
    {
        var code = await Task.Run(() => MemberDisassembler.Disassemble(image, topLevelType, id, written, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (code is null) return new(null, $"{display} is not in the compiled {image.Name}.");
        var file = string.Concat(name.Split(Path.GetInvalidFileNameChars())) is { Length: > 0 } valid ? valid : "Member";
        return new(await CacheGeneratedAsync(file + ".il", SourceText.From(header + code), cancellationToken).ConfigureAwait(false), $"The IL of {display}");
    }

    private (CompiledImage? Image, string? Error) Compile(Compilation compilation, CancellationToken cancellationToken)
    {
        if (_compiled is { } last && last.Compilation.TryGetTarget(out var same) && ReferenceEquals(same, compilation)) return (last.Image, null);
        // The text of an open editor has no encoding, which the compiler asks for to write down where the lines are.
        var encoded = compilation;
        foreach (var tree in compilation.SyntaxTrees.Where(tree => tree.Encoding is null))
            encoded = encoded.ReplaceSyntaxTree(tree, CSharpSyntaxTree.Create((CSharpSyntaxNode)tree.GetRoot(cancellationToken), (CSharpParseOptions)tree.Options, tree.FilePath, Encoding.UTF8));
        using var assembly = new MemoryStream();
        using var symbols = new MemoryStream();
        var result = encoded.Emit(assembly, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb), cancellationToken: cancellationToken);
        if (!result.Success)
            return (null, result.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) is { } error ? $"{Where(error)}{error.GetMessage()}" : null);
        var image = new CompiledImage(compilation.AssemblyName ?? "Project", ImmutableCollectionsMarshal.AsImmutableArray(assembly.ToArray()),
            ImmutableCollectionsMarshal.AsImmutableArray(symbols.ToArray()), [.. compilation.References]);
        _compiled = (new(compilation), image);
        return (image, null);

        static string Where(Diagnostic error) =>
            error.Location.GetLineSpan() is { Path.Length: > 0 } at ? $"{Path.GetFileName(at.Path)}, line {at.StartLinePosition.Line + 1}: " : "";
    }

    /// <summary>The member the position is in, or the type when it is in none, and where it is written.</summary>
    private static async Task<(ISymbol Symbol, TextSpan Span)?> DeclarationAroundAsync(Document document, int position, CancellationToken cancellationToken)
    {
        if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root
            || await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model) return null;
        ValidatePosition(position, root.FullSpan.End);
        foreach (var node in root.FindToken(Math.Min(position, Math.Max(0, root.FullSpan.End - 1))).Parent?.AncestorsAndSelf() ?? [])
        {
            var symbol = node switch
            {
                VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax } => model.GetDeclaredSymbol(node, cancellationToken),
                BaseFieldDeclarationSyntax fields => model.GetDeclaredSymbol(fields.Declaration.Variables[0], cancellationToken),
                GlobalStatementSyntax => model.GetEnclosingSymbol(node.SpanStart, cancellationToken),
                MemberDeclarationSyntax and not BaseNamespaceDeclarationSyntax => model.GetDeclaredSymbol(node, cancellationToken),
                _ => null,
            };
            if (symbol is not null) return (symbol, node is GlobalStatementSyntax ? root.Span : node.Span);
        }
        return null;
    }

    private static string NameOf(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol type => type.Name,
        IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } => symbol.ContainingType.Name,
        _ => $"{symbol.ContainingType.Name}.{symbol.Name}",
    };
}
