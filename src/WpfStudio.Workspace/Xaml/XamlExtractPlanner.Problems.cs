using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>What stops an extraction and what it endangers, found by reading the view and its code-behind.</summary>
internal static partial class XamlExtractPlanner
{
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex SimpleIdentifier();

    /// <summary>The templates whose content has a templated parent that a control compiled on its own does not see.</summary>
    private static readonly HashSet<string> Templates = new(StringComparer.Ordinal) { "ControlTemplate", "DataTemplate", "HierarchicalDataTemplate", "ItemsPanelTemplate" };

    // ------------------------------------------------------------------ Code-behind

    /// <summary>Names the code-behind uses and event handlers it holds, inside the part: both stay behind with this view.</summary>
    private static void CheckCodeBehind(Analysis analysis)
    {
        var input = analysis.Input;
        var token = analysis.Token;
        var code = input.CodeBehindText is { } codeText ? CSharpSyntaxTree.ParseText(codeText, cancellationToken: token).GetRoot(token) : null;
        var types = input.Compilation is { } compilation ? new SchemaTypeResolver(compilation, token) : null;
        var file = input.CodeBehindPath is { } codePath ? System.IO.Path.GetFileName(codePath) : "the code-behind";
        foreach (var element in analysis.Elements.Where(analysis.InPart))
        {
            token.ThrowIfCancellationRequested();
            if (code is not null && NameOf(element) is { } nameAttribute && nameAttribute.Value.Text.Trim() is { } name && SimpleIdentifier().IsMatch(name))
            {
                var uses = Uses(code, input.CodeBehindPath ?? "", input.CodeBehindText!, name);
                if (uses.Count > 0)
                    analysis.Problems.Add(new(uses.Count == 1
                        ? $"{file} uses {name}, and the code-behind stays with this view. Remove that use, or extract a part without {name}."
                        : $"{file} uses {name} {uses.Count} times, and the code-behind stays with this view. Remove those uses, or extract a part without {name}.",
                        true, [analysis.Place(nameAttribute), .. uses]));
            }
            foreach (var attribute in element.Attributes)
            {
                if (Handler(element, attribute, code, types) is not { } handler) continue;
                var places = new List<SourceLocation> { analysis.Place(attribute) };
                if (handler.Method is { } method) places.Add(Place(input.CodeBehindPath ?? "", input.CodeBehindText!, method.Identifier.SpanStart, method.Identifier.Span.Length));
                analysis.Problems.Add(new($"{attribute.Name}=\"{handler.Name}\" calls {handler.Name} in this view's code-behind, which the new control cannot reach. Use a command, or extract a part without the handler.",
                    true, places));
            }
        }
    }

    private sealed record HandlerUse(string Name, MethodDeclarationSyntax? Method);

    /// <summary>
    /// The handler an attribute names when the attribute is an event. With the project's types the event is looked up; without them,
    /// or for a type they do not know, an attribute counts as an event when the code-behind has a handler-shaped method of that name.
    /// </summary>
    private static HandlerUse? Handler(Element element, XamlSyntax.Attribute attribute, SyntaxNode? code, SchemaTypeResolver? types)
    {
        if (XamlSchemaService.IgnoredAttribute(attribute) || attribute.Name.StartsWith("xml:", StringComparison.Ordinal)) return null;
        var value = attribute.Value.Text.Trim();
        if (!SimpleIdentifier().IsMatch(value)) return null;
        var method = code?.DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault(candidate => candidate.Identifier.ValueText == value
            && candidate.ParameterList.Parameters.Count == 2 && candidate.ParameterList.Parameters[1].Type?.ToString() is { } type && type.EndsWith("Args", StringComparison.Ordinal));
        if (types is not null && Member(element, attribute, types) is { } member) return member.IsEvent ? new(value, method) : null;
        return method is null ? null : new(value, method);
    }

    /// <summary>The property or event an attribute sets, attached ones included; null when the type is not known.</summary>
    private static SchemaMember? Member(Element element, XamlSyntax.Attribute attribute, SchemaTypeResolver types)
    {
        try
        {
            var (prefix, local) = SplitName(attribute.Name);
            int dot = local.LastIndexOf('.');
            if (dot < 0) return prefix.Length == 0 && types.Resolve(element, element.Name) is { } type ? SchemaMembers.Find(type, local) : null;
            var owner = (prefix.Length > 0 ? prefix + ":" : "") + local[..dot];
            return types.Resolve(element, owner) is { } ownerType ? SchemaMembers.Find(ownerType, local[(dot + 1)..], attached: true) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The places the code-behind names <paramref name="name"/> as its own member: plain uses and this.name, not another object's
    /// member of that name, a named argument, an object initializer's member, or a local or parameter of that name.
    /// </summary>
    private static List<SourceLocation> Uses(SyntaxNode code, string path, string text, string name)
    {
        var uses = new List<SourceLocation>();
        foreach (var node in code.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (node.Identifier.ValueText != name) continue;
            switch (node.Parent)
            {
                case MemberAccessExpressionSyntax access when access.Name == node && access.Expression is not ThisExpressionSyntax:
                    continue;
                case MemberBindingExpressionSyntax or NameColonSyntax or NameEqualsSyntax or QualifiedNameSyntax or AliasQualifiedNameSyntax:
                    continue;
                case AssignmentExpressionSyntax assignment when assignment.Left == node && assignment.Parent is InitializerExpressionSyntax:
                    continue;
            }
            if (DeclaresLocal(node, name)) continue;
            uses.Add(Place(path, text, node.SpanStart, name.Length));
        }
        return uses;
    }

    private static bool DeclaresLocal(SyntaxNode node, string name)
    {
        var scope = (SyntaxNode?)node.FirstAncestorOrSelf<BaseMethodDeclarationSyntax>() ?? node.FirstAncestorOrSelf<AccessorDeclarationSyntax>()
            ?? (SyntaxNode?)node.FirstAncestorOrSelf<PropertyDeclarationSyntax>();
        return scope is not null && scope.DescendantNodes().Any(declaration => declaration switch
        {
            VariableDeclaratorSyntax variable => variable.Identifier.ValueText == name,
            ParameterSyntax parameter => parameter.Identifier.ValueText == name,
            SingleVariableDesignationSyntax designation => designation.Identifier.ValueText == name,
            ForEachStatementSyntax loop => loop.Identifier.ValueText == name,
            CatchDeclarationSyntax caught => caught.Identifier.ValueText == name,
            _ => false
        });
    }

    // ------------------------------------------------------------------ References in markup

    /// <summary>
    /// A reference markup makes by name or by tree position: an ElementName, an x:Reference, a StaticResource key, a RelativeSource
    /// that searches for an ancestor (<paramref name="Value"/> is the type's local name), or a read of the templated parent.
    /// </summary>
    private sealed record Reference(string Kind, string Value, Element Owner, XamlSyntax.Attribute Attribute, int Level = 1);

    private static IEnumerable<Extension> Extensions(string value)
    {
        if (ParseExtension(value) is not { } extension) yield break;
        yield return extension;
        foreach (var argument in extension.Arguments)
            foreach (var inner in Extensions(argument.Value))
                yield return inner;
    }

    private static string Unquote(string value)
    {
        value = value.Trim();
        return value.Length >= 2 && value[0] is '\'' or '"' && value[^1] == value[0] ? value[1..^1] : value;
    }

    /// <summary>The local name of a type written as p:Name or {x:Type p:Name}.</summary>
    private static string TypeLocal(string value)
    {
        value = Unquote(value);
        if (ParseExtension(value) is { } extension && SplitName(extension.Name).Local is "Type" or "TypeExtension")
            value = Unquote((extension.Positional ?? extension.Argument("TypeName"))?.Value ?? "");
        return SplitName(value.Trim()).Local;
    }

    private static int Level(string? value) => int.TryParse(Unquote(value ?? "1"), out var level) && level > 0 ? level : 1;

    private static IEnumerable<Reference> References(Element element)
    {
        var elementLocal = element.LocalName;
        foreach (var attribute in element.Attributes)
        {
            if (attribute.Name == "xmlns" || attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal)) continue;
            var local = SplitName(attribute.Name).Local;
            var text = attribute.Value.Text;
            // Markup extensions written as elements.
            if (local == "ElementName" && elementLocal is "Binding" or "MultiBinding" or "PriorityBinding") yield return new("ElementName", text.Trim(), element, attribute);
            if (local == "Name" && elementLocal is "Reference" or "ReferenceExtension" && element.Namespace == Language) yield return new("Reference", text.Trim(), element, attribute);
            if (local == "ResourceKey" && elementLocal is "StaticResource" or "StaticResourceExtension") yield return new("StaticResource", text.Trim(), element, attribute);
            if (elementLocal == "RelativeSource" && local == "AncestorType") yield return new("Ancestor", TypeLocal(text), element, attribute, Level(element.Attribute("AncestorLevel")?.Value.Text));
            if (elementLocal == "RelativeSource" && local == "Mode" && text.Trim() == "TemplatedParent") yield return new("TemplatedParent", "RelativeSource TemplatedParent", element, attribute);
            foreach (var extension in Extensions(text))
            {
                var name = SplitName(extension.Name).Local;
                if (extension.Argument("ElementName") is { } elementName) yield return new("ElementName", Unquote(elementName.Value), element, attribute);
                switch (name)
                {
                    case "StaticResource" or "StaticResourceExtension":
                        if ((extension.Positional ?? extension.Argument("ResourceKey"))?.Value is { } key && !Unquote(key).StartsWith('{'))
                            yield return new("StaticResource", Unquote(key), element, attribute);
                        break;
                    case "Reference" or "ReferenceExtension":
                        if ((extension.Positional ?? extension.Argument("Name"))?.Value is { } referenced) yield return new("Reference", Unquote(referenced), element, attribute);
                        break;
                    case "TemplateBinding" or "TemplateBindingExtension":
                        yield return new("TemplatedParent", "TemplateBinding", element, attribute);
                        break;
                    case "RelativeSource" or "RelativeSourceExtension":
                        var mode = Unquote((extension.Positional ?? extension.Argument("Mode"))?.Value ?? "");
                        if (mode == "TemplatedParent") yield return new("TemplatedParent", "RelativeSource TemplatedParent", element, attribute);
                        else if (extension.Argument("AncestorType") is { } type)
                            yield return new("Ancestor", TypeLocal(type.Value), element, attribute, Level(extension.Argument("AncestorLevel")?.Value));
                        break;
                }
            }
        }
    }

    /// <summary>Names, ancestors and templated parents that the new control's boundary separates from what they refer to.</summary>
    private static void CheckReferences(Analysis analysis)
    {
        var target = analysis.Target;
        var names = new Dictionary<string, (Element Element, XamlSyntax.Attribute Attribute)>(StringComparer.Ordinal);
        foreach (var element in analysis.Elements)
            if (NameOf(element) is { } attribute) names.TryAdd(attribute.Value.Text.Trim(), (element, attribute));
        bool inTemplate = false;
        for (var ancestor = target.Parent; ancestor is not null; ancestor = ancestor.Parent) inTemplate |= Templates.Contains(ancestor.LocalName);
        foreach (var element in analysis.Elements)
        {
            analysis.Token.ThrowIfCancellationRequested();
            bool inside = analysis.InPart(element);
            foreach (var reference in References(element))
            {
                switch (reference.Kind)
                {
                    case "ElementName" or "Reference":
                        if (!names.TryGetValue(reference.Value, out var named)) break;
                        var spelled = reference.Kind == "ElementName" ? $"ElementName={reference.Value}" : $"x:Reference {reference.Value}";
                        var what = reference.Kind == "ElementName" ? "binding" : "reference";
                        bool isTarget = ReferenceEquals(named.Element, target), namedInside = analysis.InPart(named.Element) && !isTarget;
                        string? message = (inside, namedInside, isTarget) switch
                        {
                            (true, false, false) => $"{spelled} names an element outside the extracted part. The new control has names of its own, so this {what} will find nothing.",
                            (true, false, true) => $"{spelled} names the extracted element itself, whose name stays on the new tag in this view, so this {what} will find nothing.",
                            (false, true, _) => $"{spelled} in this view names an element that moves into the new control, where this view can no longer find it.",
                            (false, false, true) => $"{spelled} will name the new control instead of the {target.LocalName}, because the name stays on its tag. Check what the {what} reads from it.",
                            _ => null
                        };
                        if (message is not null) analysis.Problems.Add(new(message, false, [analysis.Place(reference.Attribute), analysis.Place(named.Attribute)]));
                        break;
                    case "Ancestor" when inside:
                        if (FoundInside(analysis, reference)) break;
                        analysis.Problems.Add(new($"RelativeSource AncestorType={reference.Value} looks for an ancestor outside the extracted part, so its search now passes the new UserControl; "
                            + "an AncestorType the UserControl also is, such as UserControl or Control, finds the new control first.", false, [analysis.Place(reference.Attribute)]));
                        break;
                    case "TemplatedParent" when inside && inTemplate:
                        analysis.Problems.Add(new($"{reference.Value} reads the control this template belongs to, which the new UserControl does not have: it is compiled on its own.",
                            false, [analysis.Place(reference.Attribute)]));
                        break;
                }
            }
        }
    }

    /// <summary>Whether an ancestor search ends inside the part: the type is found as often as AncestorLevel asks before the part's edge.</summary>
    private static bool FoundInside(Analysis analysis, Reference reference)
    {
        int found = 0;
        for (var ancestor = reference.Owner.Parent; ancestor is not null && analysis.InPart(ancestor); ancestor = ancestor.Parent)
            if (!ancestor.LocalName.Contains('.') && ancestor.LocalName == reference.Value && ++found >= reference.Level) return true;
        return false;
    }

    // ------------------------------------------------------------------ Resources

    private static IEnumerable<Element> SelfAndDescendants(Element element) => new[] { element }.Concat(element.Children.SelectMany(SelfAndDescendants));

    /// <summary>The keyed entries of a Resources property element, those in dictionaries merged inline included.</summary>
    private static IEnumerable<(string Key, Element Definition)> Keyed(Element resources) =>
        SelfAndDescendants(resources).Where(element => element != resources && (element.Parent == resources || element.Parent?.LocalName == "ResourceDictionary"))
            .Select(element => (Key: element.Attribute(Language, "Key")?.Value.Text.Trim(), Definition: element))
            .Where(entry => entry.Key is { Length: > 0 } && !entry.Key.StartsWith('{'))
            .Select(entry => (entry.Key!, entry.Definition));

    /// <summary>
    /// This view's resources a StaticResource in the part needs: those on the part's ancestors, nearest first, and the ones they in
    /// turn need. A StaticResource is looked up when the new control loads, before it is in this view, so none of these is found
    /// then. Keys this view does not define, such as App.xaml's, resolve as before and are left alone.
    /// </summary>
    private static void CollectResources(Analysis analysis)
    {
        var target = analysis.Target;
        var definitions = new Dictionary<string, Element>(StringComparer.Ordinal);
        for (var ancestor = target.Parent; ancestor is not null; ancestor = ancestor.Parent)
            foreach (var resources in ancestor.Children.Where(child => child.LocalName.EndsWith(".Resources", StringComparison.Ordinal)))
                foreach (var (key, definition) in Keyed(resources)) definitions.TryAdd(key, definition);
        var uses = new Dictionary<string, List<SourceLocation>>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        foreach (var reference in SelfAndDescendants(target).SelectMany(References).Where(reference => reference.Kind == "StaticResource"))
        {
            if (FoundInPart(analysis, reference) || !definitions.ContainsKey(reference.Value)) continue;
            if (!uses.TryGetValue(reference.Value, out var places))
            {
                uses[reference.Value] = places = [];
                queue.Enqueue(reference.Value);
            }
            places.Add(analysis.Place(reference.Attribute));
        }
        var needed = new Dictionary<string, Element>(StringComparer.Ordinal);
        while (queue.TryDequeue(out var key))
        {
            if (!needed.TryAdd(key, definitions[key])) continue;
            foreach (var reference in SelfAndDescendants(definitions[key]).SelectMany(References).Where(reference => reference.Kind == "StaticResource"))
            {
                if (!definitions.ContainsKey(reference.Value) || needed.ContainsKey(reference.Value)) continue;
                if (!uses.TryGetValue(reference.Value, out var places)) uses[reference.Value] = places = [];
                places.Add(analysis.Place(reference.Attribute));
                queue.Enqueue(reference.Value);
            }
        }
        foreach (var (key, definition) in needed.OrderBy(entry => entry.Value.Start))
        {
            analysis.Resources.Add((key, definition));
            var keyPlace = definition.Attribute(Language, "Key") is { } keyAttribute ? analysis.Place(keyAttribute) : analysis.Place(definition);
            analysis.Problems.Add(new($"{key} is a resource of this view. It is copied into the new control's resources, because a StaticResource there is looked up before the control is in this view.",
                false, [.. uses[key], keyPlace],
                $"{key} is a resource of this view, and its StaticResource lookup fails when the new control loads. Copy the resources, or move {key} to App.xaml."));
        }
    }

    /// <summary>
    /// Whether a StaticResource finds its key inside the part: in the resources of the element that uses it or of an ancestor up to
    /// the extracted element, defined before the use, as a StaticResource lookup sees them. A key a sibling defines is not seen.
    /// </summary>
    private static bool FoundInPart(Analysis analysis, Reference reference)
    {
        for (var element = reference.Owner; element is not null && analysis.InPart(element); element = element.Parent)
            foreach (var resources in element.Children.Where(child => child.LocalName.EndsWith(".Resources", StringComparison.Ordinal)))
                foreach (var (key, definition) in Keyed(resources))
                    if (key == reference.Value && definition.End <= reference.Attribute.NameStart) return true;
        return false;
    }

    // ------------------------------------------------------------------ Design-time data context

    /// <summary>
    /// The d:DataContext the part was designed with: the nearest ancestor's. An ancestor in between that sets the run-time DataContext
    /// changes what the part binds to, so none is carried past it; nor is one when the element declares its own.
    /// </summary>
    private static XamlSyntax.Attribute? DesignContext(Analysis analysis)
    {
        if (HasContext(analysis.Target, design: true)) return null;
        for (var ancestor = analysis.Target.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor.LocalName.Contains('.')) continue;
            if (ancestor.Attribute(Design, "DataContext") is { } design) return design;
            if (HasContext(ancestor, design: false)) return null;
        }
        return null;
    }

    private static bool HasContext(Element element, bool design) =>
        (design ? element.Attribute(Design, "DataContext") : element.Attribute("DataContext")) is not null
        || element.Children.Any(child => child.LocalName.EndsWith(".DataContext", StringComparison.Ordinal) && (child.Namespace == Design) == design);
}
