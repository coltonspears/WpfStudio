using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// The C# a binding needs: <paramref name="Edit"/> applies to <paramref name="OriginalText"/> of <paramref name="Path"/>, and
/// <paramref name="NameOffset"/> is where the new member's name is in the text after it.
/// </summary>
internal sealed record XamlBindingMemberProposal(string Path, string OriginalText, TextEdit Edit, int NameOffset, string Description, string? Warning = null);

/// <summary>
/// Writes the property or command a binding names into its view model, the way that class already writes its members: a
/// CommunityToolkit <c>[ObservableProperty]</c> or <c>[RelayCommand]</c>, a property that calls the class's SetProperty or
/// OnPropertyChanged, or an auto-property. It proposes source text only; nothing is loaded, run or saved.
/// </summary>
internal static class XamlBindingMemberGenerator
{
    private const string ToolkitObservableObject = "CommunityToolkit.Mvvm.ComponentModel.ObservableObject";
    private const string ObservableProperty = "CommunityToolkit.Mvvm.ComponentModel.ObservablePropertyAttribute";
    private const string RelayCommand = "CommunityToolkit.Mvvm.Input.RelayCommandAttribute";

    private enum Pattern { ToolkitProperty, ToolkitField, SetProperty, Notify, Auto }

    /// <summary>The type a property for this binding should have, written fully qualified, and whether it is a value type.</summary>
    internal static (string Text, bool IsValueType) PropertyType(XamlMissingBindingMember member, Compilation compilation)
    {
        (string, bool) Object = ("object", false);
        if (member.HasConverter) return Object;
        switch (member.TargetProperty)
        {
            case "Text" or "Title" or "Header" or "Content" or "ToolTip" or "Watermark" or "Description" or "Label":
                return ("string", false);
            case "ItemsSource":
                return ("global::System.Collections.ObjectModel.ObservableCollection<" + (member.ItemType is null ? "object" : Qualified(member.ItemType)) + ">", false);
            case "SelectedItem":
                return member.ItemType is null ? Object : (Qualified(member.ItemType), member.ItemType.IsValueType);
            case "SelectedIndex":
                return ("int", true);
            case "Value" or "Minimum" or "Maximum" or "Width" or "Height" or "FontSize" or "Opacity":
                return ("double", true);
            case "Visibility":
                return ("global::System.Windows.Visibility", true);
        }
        if (member.TargetProperty.StartsWith("Is", StringComparison.Ordinal) && member.TargetProperty.Length > 2 && char.IsUpper(member.TargetProperty[2])
            && (member.TargetType is null || IsBoolean(member.TargetType))) return ("bool", true);
        var type = member.TargetType;
        if (type is not null && IsBoolean(type)) return ("bool", true);
        if (type is null || type.TypeKind == TypeKind.Error || type.SpecialType == SpecialType.System_Object) return Object;
        if (type.SpecialType == SpecialType.System_Collections_IEnumerable) return ("global::System.Collections.ObjectModel.ObservableCollection<object>", false);
        if (type.SpecialType == SpecialType.System_String) return ("string", false);
        return compilation.IsSymbolAccessibleWithin(type, member.Owner) ? (Qualified(type), type.IsValueType) : Object;
    }

    private static bool IsBoolean(ITypeSymbol type) => type.SpecialType == SpecialType.System_Boolean
        || type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable && nullable.TypeArguments[0].SpecialType == SpecialType.System_Boolean;

    private static string Qualified(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
        SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers));

    public static async Task<XamlBindingMemberProposal?> CreateAsync(Solution solution, Compilation compilation, XamlMissingBindingMember member, bool command,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var owner = member.Owner;
        if (!SyntaxFacts.IsValidIdentifier(member.Name) || SyntaxFacts.GetKeywordKind(member.Name) != SyntaxKind.None || owner.IsStatic) return null;
        for (var type = owner; type is not null; type = type.BaseType)
            if (type.GetMembers(member.Name).Length != 0) return null;

        // The class's own declarations, minus generated ones.
        var parts = new List<(Document Document, ClassDeclarationSyntax Declaration)>();
        foreach (var reference in owner.DeclaringSyntaxReferences)
        {
            if (solution.GetDocument(reference.SyntaxTree) is not { FilePath: { } path } part || Generated(path)) continue;
            if (await reference.GetSyntaxAsync(token).ConfigureAwait(false) is not ClassDeclarationSyntax partDeclaration || partDeclaration.ContainsDiagnostics) return null;
            parts.Add((part, partDeclaration));
        }
        if (parts.Count == 0) return null;
        bool partial = parts.All(part => part.Declaration.Modifiers.Any(SyntaxKind.PartialKeyword));
        bool toolkit = partial && IsToolkit(owner);
        var fields = owner.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsImplicitlyDeclared && HasAttribute(field, ObservableProperty)).ToArray();
        var properties = owner.GetMembers().OfType<IPropertySymbol>().Where(property => HasAttribute(property, ObservableProperty)).ToArray();
        var tree = parts[0].Declaration.SyntaxTree;
        var language = tree.Options is CSharpParseOptions options ? options.LanguageVersion : LanguageVersion.Default;
        bool nullable = compilation.Options.NullableContextOptions != NullableContextOptions.Disable;

        string? warning = null;
        string text, kindWord;
        bool isMethod = false, isField = false;
        if (command)
        {
            kindWord = "command";
            bool suffixed = member.Name.EndsWith("Command", StringComparison.Ordinal) && member.Name.Length > "Command".Length;
            if (toolkit && suffixed)
            {
                isMethod = true;
                text = $"[global::CommunityToolkit.Mvvm.Input.RelayCommand]\nprivate void {member.Name[..^"Command".Length]}()\n{{\n}}";
            }
            else
            {
                var relay = compilation.GetTypeByMetadataName("CommunityToolkit.Mvvm.Input.RelayCommand");
                var initializer = relay is not null ? " = new global::CommunityToolkit.Mvvm.Input.RelayCommand(() => { });" : "";
                if (relay is null) warning = $"No command class was found; assign {member.Name} in the constructor.";
                text = $"public global::System.Windows.Input.ICommand {member.Name} {{ get; }}{initializer}";
            }
        }
        else
        {
            kindWord = "property";
            var (type, isValueType) = PropertyType(member, compilation);
            string declared = type, initializer = "";
            if (type == "string") initializer = " = \"\"";
            else if (type.StartsWith("global::System.Collections.ObjectModel.ObservableCollection<", StringComparison.Ordinal)) initializer = " = new()";
            else if (nullable && !isValueType) declared = type + "?";
            var pattern = toolkit
                ? properties.Length > 0 || fields.Length == 0 && language >= LanguageVersion.CSharp14 ? Pattern.ToolkitProperty : Pattern.ToolkitField
                : Setter(owner) is not null ? Pattern.SetProperty : Notifier(owner) is not null ? Pattern.Notify : Pattern.Auto;
            var field = FieldName(owner, member.Name);
            switch (pattern)
            {
                case Pattern.ToolkitProperty:
                    text = $"[global::CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]\npublic partial {declared} {member.Name} {{ get; set; }}{(initializer.Length > 0 ? initializer + ";" : "")}";
                    break;
                case Pattern.ToolkitField:
                    isField = true;
                    text = $"[global::CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]\nprivate {declared} {field}{initializer};";
                    break;
                case Pattern.SetProperty:
                    text = $"private {declared} {field}{initializer};\n\npublic {declared} {member.Name}\n{{\n\tget => {field};\n\tset => {Setter(owner)}(ref {field}, value);\n}}";
                    break;
                case Pattern.Notify:
                    var (notify, callerName) = Notifier(owner)!.Value;
                    text = $"private {declared} {field}{initializer};\n\npublic {declared} {member.Name}\n{{\n\tget => {field};\n\tset\n\t{{\n"
                        + $"\t\tif (global::System.Collections.Generic.EqualityComparer<{declared}>.Default.Equals({field}, value)) return;\n\t\t{field} = value;\n"
                        + $"\t\t{notify}({(callerName ? "" : $"nameof({member.Name})")});\n\t}}\n}}";
                    break;
                default:
                    text = $"public {declared} {member.Name} {{ get; set; }}{(initializer.Length > 0 ? initializer + ";" : "")}";
                    break;
            }
        }

        // The declaration that already has members of this kind takes it, after the last of them.
        bool SameKind(MemberDeclarationSyntax candidate) => isMethod ? candidate is MethodDeclarationSyntax
            : isField ? candidate is FieldDeclarationSyntax field && field.AttributeLists.Count > 0
            : candidate is PropertyDeclarationSyntax || !command && candidate is FieldDeclarationSyntax { AttributeLists.Count: > 0 } && toolkit;
        var chosen = parts.FindIndex(part => part.Declaration.Members.Any(SameKind));
        var (document, declaration) = parts[chosen < 0 ? 0 : chosen];
        if (!File.Exists(document.FilePath!)) return null;
        try
        {
            if ((File.GetAttributes(document.FilePath!) & FileAttributes.ReadOnly) != 0) return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        var before = await document.GetTextAsync(token).ConfigureAwait(false);
        var original = before.ToString();
        string newline = original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var declarationLine = before.Lines.GetLineFromPosition(declaration.SpanStart);
        string classIndent = new(original[declarationLine.Start..declaration.SpanStart].TakeWhile(character => character is ' ' or '\t').ToArray());
        string memberIndent = MemberIndent(before, declaration, classIndent);
        string unit = memberIndent.Length > classIndent.Length && memberIndent.StartsWith(classIndent, StringComparison.Ordinal) ? memberIndent[classIndent.Length..] : "    ";
        string body = string.Join(newline, text.Replace("\t", unit, StringComparison.Ordinal).Split('\n').Select(line => line.Length == 0 ? "" : memberIndent + line));

        int insertion, replaced = 0;
        string inserted;
        var anchor = declaration.Members.LastOrDefault(SameKind) ?? declaration.Members.LastOrDefault();
        if (anchor is not null)
        {
            // A comment that ends the last member's line stays with it.
            var trailing = anchor.GetTrailingTrivia().LastOrDefault(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia));
            insertion = trailing.Span.End > anchor.Span.End ? trailing.Span.End : anchor.Span.End;
            // A blank line between members where the class has them.
            int index = declaration.Members.IndexOf(anchor);
            bool spaced = index > 0 ? original[declaration.Members[index - 1].Span.End..anchor.SpanStart].Count(character => character == '\n') > 1
                : text.Contains('\n') || isMethod;
            inserted = newline + (spaced ? newline : "") + body;
        }
        else
        {
            var closingLine = before.Lines.GetLineFromPosition(declaration.CloseBraceToken.SpanStart);
            bool closingOwnLine = original[closingLine.Start..declaration.CloseBraceToken.SpanStart].All(character => character is ' ' or '\t');
            insertion = closingOwnLine ? closingLine.Start : declaration.CloseBraceToken.SpanStart;
            // In "{ }" the space goes: the braces get lines of their own.
            while (!closingOwnLine && insertion > declaration.OpenBraceToken.Span.End && original[insertion - 1] is ' ' or '\t')
            {
                insertion--;
                replaced++;
            }
            inserted = (insertion > 0 && original[insertion - 1] is not ('\r' or '\n') ? newline : "") + body + newline + (closingOwnLine ? "" : classIndent);
        }

        // Shorten the qualified names the class's usings already cover, then check that what was written parses.
        var changed = document.WithText(before.WithChanges(new TextChange(new TextSpan(insertion, replaced), inserted)));
        var root = await changed.GetSyntaxRootAsync(token).ConfigureAwait(false);
        if (root is null) return null;
        var span = new TextSpan(insertion, inserted.Length);
        var nodes = root.DescendantNodes(span).Where(node => span.Contains(node.Span) && node is QualifiedNameSyntax or AliasQualifiedNameSyntax or MemberAccessExpressionSyntax).ToArray();
        var annotated = changed.WithSyntaxRoot(root.ReplaceNodes(nodes, (_, node) => node.WithAdditionalAnnotations(Simplifier.Annotation)));
        string after;
        try
        {
            after = (await (await Simplifier.ReduceAsync(annotated, Simplifier.Annotation, null, token).ConfigureAwait(false)).GetTextAsync(token).ConfigureAwait(false)).ToString();
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            after = (await changed.GetTextAsync(token).ConfigureAwait(false)).ToString();
        }
        int prefix = 0;
        while (prefix < original.Length && prefix < after.Length && original[prefix] == after[prefix]) prefix++;
        int suffix = 0;
        while (suffix < original.Length - prefix && suffix < after.Length - prefix && original[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
        var edit = new TextEdit(prefix, original.Length - prefix - suffix, after[prefix..(after.Length - suffix)]);
        var parsed = CSharpSyntaxTree.ParseText(after, (CSharpParseOptions)tree.Options, cancellationToken: token);
        var newSpan = new TextSpan(prefix, edit.NewText.Length);
        if (parsed.GetDiagnostics(token).Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Location.SourceSpan.IntersectsWith(newSpan))) return null;
        var nameText = isMethod ? member.Name[..^"Command".Length] : isField ? FieldName(owner, member.Name) : member.Name;
        var nameAt = after.IndexOf(" " + nameText, prefix, StringComparison.Ordinal);
        var description = command ? (isMethod ? $"[RelayCommand] {nameText}" : $"command {member.Name}") : $"{kindWord} {member.Name}";
        return new(Path.GetFullPath(document.FilePath!), original, edit, nameAt < 0 ? prefix : nameAt + 1, description, warning);
    }

    private static bool IsToolkit(INamedTypeSymbol owner)
    {
        for (var type = owner; type is not null; type = type.BaseType)
            if (type.ToDisplayString() == ToolkitObservableObject) return true;
        return owner.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() is "CommunityToolkit.Mvvm.ComponentModel.ObservableObjectAttribute"
            or "CommunityToolkit.Mvvm.ComponentModel.INotifyPropertyChangedAttribute")
            || owner.GetMembers().Any(member => HasAttribute(member, ObservableProperty) || HasAttribute(member, RelayCommand));
    }

    private static bool HasAttribute(ISymbol symbol, string name) => symbol.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == name);

    private static IEnumerable<IMethodSymbol> Methods(INamedTypeSymbol owner)
    {
        for (var type = owner; type is not null; type = type.BaseType)
            foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
                if (method.MethodKind == MethodKind.Ordinary && !method.IsStatic && (SymbolEqualityComparer.Default.Equals(type, owner) || method.DeclaredAccessibility is not Accessibility.Private))
                    yield return method;
    }

    /// <summary>The class's SetProperty(ref field, value) helper, under the names MVVM libraries give it.</summary>
    private static string? Setter(INamedTypeSymbol owner) => Methods(owner).FirstOrDefault(method =>
        method.Name is "SetProperty" or "SetField" or "Set" or "RaiseAndSetIfChanged" && method.IsGenericMethod && method.Parameters.Length >= 2
        && method.Parameters[0].RefKind == RefKind.Ref)?.Name;

    /// <summary>The class's property-changed notifier, and whether it takes the caller's name by itself.</summary>
    private static (string Name, bool CallerName)? Notifier(INamedTypeSymbol owner) => Methods(owner)
        .Where(method => method.Name is "OnPropertyChanged" or "RaisePropertyChanged" or "NotifyPropertyChanged" or "NotifyOfPropertyChange"
            && method.Parameters.Length == 1 && method.Parameters[0].Type.SpecialType == SpecialType.System_String)
        .Select(method => ((string, bool)?)(method.Name, method.Parameters[0].IsOptional
            && method.Parameters[0].GetAttributes().Any(attribute => attribute.AttributeClass?.Name == "CallerMemberNameAttribute")))
        .FirstOrDefault();

    /// <summary>A backing field named as the class names its fields: <c>_total</c>, <c>total</c> or <c>m_total</c>.</summary>
    private static string FieldName(INamedTypeSymbol owner, string property)
    {
        var camel = char.ToLowerInvariant(property[0]) + property[1..];
        var named = owner.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsImplicitlyDeclared && !field.IsStatic && !field.IsConst).Select(field => field.Name).ToArray();
        string prefix = named.Any(name => name.StartsWith("m_", StringComparison.Ordinal)) ? "m_"
            : named.Length > 0 && named.All(name => !name.StartsWith('_')) ? "" : "_";
        var name = prefix + camel;
        if (SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None) name = "@" + name;
        for (int number = 2; owner.GetMembers(name).Length != 0; number++) name = prefix + camel + number;
        return name;
    }

    private static bool Generated(string path) =>
        path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase) ||
        GeneratedPaths.IsIntermediate(path);

    private static string MemberIndent(SourceText text, ClassDeclarationSyntax declaration, string classIndent)
    {
        foreach (var member in declaration.Members)
        {
            var line = text.Lines.GetLineFromPosition(member.SpanStart);
            string indentation = text.ToString(TextSpan.FromBounds(line.Start, member.SpanStart));
            if (indentation.Length > classIndent.Length && indentation.All(character => character is ' ' or '\t')) return indentation;
        }
        return classIndent + (classIndent.Contains('\t') ? "\t" : "    ");
    }
}
