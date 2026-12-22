using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Workspace.Xaml;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace;

internal static partial class UnusedCodeFinder
{
    // A qualified XAML name in an attribute value: local:Converter, {x:Static local:Settings.Default}, Property="local:Panel.Size".
    [GeneratedRegex(@"(?<![\w.:/])([A-Za-z_]\w*):([A-Za-z_]\w*)(?:\.([A-Za-z_]\w*))?")]
    private static partial Regex QualifiedName();

    private sealed partial class State
    {
        /// <summary>
        /// The uses the XAML language service's binding and event occurrences do not cover: element types, attached properties and
        /// their owners, properties set as attributes, x:Class, and types and members named in values (x:Type, x:Static, DataType,
        /// TargetType, Setter.Property). Read with the shared XAML reader and resolved with the shared XAML type resolver.
        /// </summary>
        private void ResolveXaml(UnusedCodeXamlFile file, string text, Compilation compilation, CancellationToken token)
        {
            IReadOnlyList<Element> elements;
            try
            {
                elements = Read(text, token);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return;
            }
            var resolver = new SchemaTypeResolver(compilation, token);
            SourceText? lines = null;
            foreach (var element in elements)
            {
                token.ThrowIfCancellationRequested();
                var (prefix, local) = SplitName(element.Name);
                int dot = local.IndexOf('.');
                INamedTypeSymbol? elementType = null;
                if (dot > 0)
                {
                    // A property element: <local:Panel.Size> or <Button.Content>.
                    var owner = resolver.Resolve(element, Qualify(prefix, local[..dot]));
                    Use(owner);
                    UseMembers(owner, local[(dot + 1)..]);
                }
                else
                {
                    elementType = resolver.Resolve(element, element.Name);
                    Use(elementType);
                }
                if (local == "DataGrid" && _dataGrid is null && element.Attribute("AutoGenerateColumns")?.Value.Text.Trim() is not ("False" or "false"))
                {
                    lines ??= SourceText.From(text);
                    _dataGrid = $"{Path.GetFileName(file.Path)} line {lines.Lines.GetLineFromPosition(element.NameStart).LineNumber + 1}";
                }
                foreach (var attribute in element.Attributes)
                {
                    if (attribute.Name == "xmlns" || attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal)) continue;
                    var (attributePrefix, attributeLocal) = SplitName(attribute.Name);
                    string? ns = attributePrefix.Length == 0 ? null : element.LookupNamespace(attributePrefix);
                    string value = attribute.Value.Text;
                    if (ns == Language)
                    {
                        if (attributeLocal is "Class" or "Subclass") Use(compilation.GetTypeByMetadataName(value.Trim()));
                    }
                    else if (attributeLocal.IndexOf('.') is > 0 and var attributeDot)
                    {
                        // An attached property or event: local:Panel.Size="2" or Grid.Row="1".
                        var owner = resolver.Resolve(element, Qualify(attributePrefix, attributeLocal[..attributeDot]));
                        Use(owner);
                        UseMembers(owner, attributeLocal[(attributeDot + 1)..]);
                    }
                    else if (attributePrefix.Length == 0 && elementType is not null) UseMembers(elementType, attributeLocal);
                    // Setter Property="Size" and Trigger Property="Size" name a member of the style's or template's target type.
                    if (attributePrefix.Length == 0 && attributeLocal == "Property" && !value.Contains(':') && !value.Contains('.')
                        && TargetType(element, resolver) is { } target) UseMembers(target, value.Trim());
                    foreach (Match match in QualifiedName().Matches(value))
                    {
                        if (element.LookupNamespace(match.Groups[1].Value) is null) continue;
                        var type = resolver.Resolve(element, match.Groups[1].Value + ":" + match.Groups[2].Value);
                        Use(type);
                        if (match.Groups[3].Success) UseMembers(type, match.Groups[3].Value);
                    }
                }
            }

            void Use(ISymbol? symbol)
            {
                if (symbol is not null) Mark(symbol.OriginalDefinition, file.Path, 0, UseKind.Xaml, false, false);
            }

            // The member and the dependency property, routed event and attached accessors that go with its name, in the type or its bases.
            void UseMembers(INamedTypeSymbol? type, string name)
            {
                if (name.Length == 0) return;
                for (var current = type; current is not null; current = current.BaseType)
                foreach (var memberName in new[] { name, name + "Property", name + "Event", "Get" + name, "Set" + name })
                foreach (var member in current.GetMembers(memberName))
                    Use(member);
            }
        }

        private static string Qualify(string prefix, string local) => prefix.Length == 0 ? local : prefix + ":" + local;

        /// <summary>The TargetType of the nearest style or template around a setter or trigger.</summary>
        private static INamedTypeSymbol? TargetType(Element element, SchemaTypeResolver resolver)
        {
            for (var current = element.Parent; current is not null; current = current.Parent)
                if (current.Attribute("TargetType") is { } target) return resolver.ResolveTypeValue(current, target.Value.Text);
            return null;
        }
    }
}
