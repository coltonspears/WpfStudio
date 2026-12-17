using Microsoft.CodeAnalysis;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// A binding's last step names a property its declared source does not have. <paramref name="TargetProperty"/> is the property the
/// binding sets and <paramref name="TargetType"/> its type when known; <paramref name="ItemType"/> the item type of the element's
/// ItemsSource, for a SelectedItem; <paramref name="HasConverter"/> says the source's type need not match the target's.
/// </summary>
public sealed record XamlMissingBindingMember(INamedTypeSymbol Owner, string Name, string TargetProperty, ITypeSymbol? TargetType,
    ITypeSymbol? ItemType, bool HasConverter, string? Mode);

public sealed partial class XamlLanguageService
{
    /// <summary>
    /// The member a binding at <paramref name="position"/> needs and its declared source lacks, when that source is a class of the
    /// solution's own source. Only the path's last step qualifies: what a step in the middle must be is not known.
    /// </summary>
    public XamlMissingBindingMember? FindMissingMember(string text, int position, Compilation compilation, CancellationToken token = default, XamlResourceContext? resources = null)
    {
        var resolver = new SourceResolver(compilation, token, resources);
        foreach (var attribute in Read(text, token).SelectMany(element => element.Attributes))
        {
            if (position < attribute.ValueStart || position > attribute.ValueEnd || IgnoredBindingAttribute(attribute)) continue;
            var binding = GetBinding(attribute);
            if (binding is null || !binding.Complete || !TrySegments(binding.Path, out var segments) || segments.Count == 0) continue;
            var steps = resolver.Walk(attribute, binding, segments).ToArray();
            if (steps.Length != segments.Count || steps[^1] is not { IsMissing: true } step || step.Segment.Kind != SegmentKind.Property) continue;
            var span = attribute.Value.Span(binding.Start + step.Segment.Start, step.Segment.Length);
            if (position < span.Start || position > span.Start + span.Length) continue;
            if (step.Source.Type is not INamedTypeSymbol { TypeKind: TypeKind.Class } owner || !owner.Locations.Any(location => location.IsInSource)) return null;

            // The property the binding sets: the attribute's, or for a Binding element, that of the property element around it.
            var target = attribute.Owner;
            var property = attribute.Name;
            if (IsPresentationElement(attribute.Owner, "Binding") && attribute.Name == "Path")
            {
                var holder = attribute.Owner.Parent;
                if (holder is null || !holder.LocalName.Contains('.') || holder.Parent is null) return null;
                property = holder.LocalName.Split('.')[^1];
                target = holder.Parent;
            }
            if (property.Contains('.') || property.Contains(':')) return null;
            var types = new SchemaTypeResolver(compilation, token);
            var targetType = types.Resolve(target, target.Name) is { } element && SchemaMembers.Find(element, property) is { IsEvent: false } member ? member.ValueType : null;
            bool converter = binding.Extension?.Argument("Converter") is not null || attribute.Owner.Attribute("Converter") is not null && binding.Extension is null;
            var mode = binding.Extension?.Argument("Mode")?.Value.Trim() ?? (binding.Extension is null ? attribute.Owner.Attribute("Mode")?.Value.Text.Trim() : null);
            ITypeSymbol? item = null;
            if (property is "SelectedItem" or "SelectedValue" && target.Attribute("ItemsSource") is { } items && GetBinding(items) is { Complete: true } source
                && TrySegments(source.Path, out var sourceSegments) && sourceSegments.Count > 0)
            {
                var walked = resolver.Walk(items, source, sourceSegments).ToArray();
                if (walked.Length == sourceSegments.Count && walked[^1].Result.Type is { } collection) item = ItemType(collection);
            }
            return new(owner, step.Segment.Name, property, targetType, item, converter, mode);
        }
        return null;
    }
}
