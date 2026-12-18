using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static WpfStudio.Workspace.TypeFileSyntax;

namespace WpfStudio.Workspace;

/// <summary>"Rename file to match type": the type a file is named after, and the name it would get.</summary>
public sealed record TypeFileRenamePlan(string TypeName, string OldPath, string NewPath);

/// <summary>
/// Decides whether a C# file should be renamed after the type it declares. A file with one type is; a file with several is when
/// exactly one of them is public and the others are internal or file-local helpers of it, or when all but one are file-local.
/// Code-behind files, generated files and names with more than one dot (such as Customer.Validation.cs, a part of a type) are
/// never offered: the first are renamed with their XAML, the others are named so on purpose.
/// </summary>
public static class TypeFileRenamer
{
    /// <summary>The rename for the file at <paramref name="path"/>, or why there is none. <paramref name="exists"/> says whether a file is there already.</summary>
    public static (TypeFileRenamePlan? Plan, string? Problem) Find(CompilationUnitSyntax root, string path, Func<string, bool> exists)
    {
        var file = Path.GetFileName(path);
        if (GeneratedPaths.IsIntermediate(path) || file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase))
            return (null, $"{file} is generated.");
        if (file.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase))
            return (null, $"{file} is a code-behind file. Rename the view in Solution Explorer: the XAML and its code-behind are renamed together.");
        var stem = FileStem(path);
        if (stem.Contains('.', StringComparison.Ordinal)) return (null, $"{file} has a name in parts, as a part of a type often does, so it keeps its name.");
        var types = TopLevelTypes(root);
        if (types.Count == 0) return (null, $"{file} declares no type.");
        var main = MainType(types);
        if (main is null) return (null, $"{file} declares several types. Move the others to their own files first.");
        var name = Name(main);
        if (name == stem) return (null, $"{file} is already named after {name}.");
        var directory = Path.GetDirectoryName(path) ?? "";
        var parameters = TypeParameters(main);
        // A generic type gives way to a non-generic type of its name in the folder.
        var plain = Path.Combine(directory, FileName(name, parameters, braces: false));
        var target = parameters.Count > 0 && exists(plain) && !string.Equals(Path.GetFullPath(plain), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(directory, FileName(name, parameters, braces: true)) : plain;
        if (string.Equals(Path.GetFileName(target), file, StringComparison.Ordinal)) return (null, $"{file} is already named after {name}.");
        // Only the letter case differs: Windows sees the same file, which a rename can still change.
        var caseOnly = string.Equals(Path.GetFileName(target), file, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && exists(target)) return (null, $"{Path.GetFileName(target)} already exists in this folder.");
        return (new TypeFileRenamePlan(name, path, target), null);
    }

    /// <summary>The type a file is named after: its only type, or the one more visible than all the others.</summary>
    private static MemberDeclarationSyntax? MainType(IReadOnlyList<MemberDeclarationSyntax> types)
    {
        // One type declared in several parts in the same file is still one type.
        var distinct = types.GroupBy(type => (Name(type), TypeParameters(type).Count)).Select(group => group.First()).ToArray();
        if (distinct.Length == 1) return distinct[0];
        var visible = distinct.Where(type => Visibility(type) == 2).ToArray();
        if (visible.Length == 1) return visible[0];
        if (visible.Length > 1) return null;
        var notFileLocal = distinct.Where(type => Visibility(type) == 1).ToArray();
        return notFileLocal.Length == 1 ? notFileLocal[0] : null;
    }

    /// <summary>2 for public, 1 for internal (the default of a type outside any other), 0 for file-local.</summary>
    private static int Visibility(MemberDeclarationSyntax type) =>
        type.Modifiers.Any(SyntaxKind.PublicKeyword) ? 2 : type.Modifiers.Any(SyntaxKind.FileKeyword) ? 0 : 1;
}
