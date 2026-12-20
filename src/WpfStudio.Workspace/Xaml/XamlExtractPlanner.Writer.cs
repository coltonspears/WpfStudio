using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>The new control's files and the edits to the view and, where it lists files, the project file.</summary>
internal static partial class XamlExtractPlanner
{
    private const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>A word followed by a colon and a name, as a prefix is written in a value: local:Card, {x:Static p:T.M}, (p:Owner.Property).</summary>
    [GeneratedRegex(@"(?<![\w.:])([A-Za-z_][\w.-]*):(?=[A-Za-z_])")]
    private static partial Regex PrefixInValue();

    /// <summary>Attributes that place the element in its parent. They stay on the new tag and leave the moved element.</summary>
    private static readonly HashSet<string> Placement = new(StringComparer.Ordinal)
    {
        "Grid.Row", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan", "DockPanel.Dock", "Panel.ZIndex", "Margin", "HorizontalAlignment",
        "VerticalAlignment", "Width", "Height", "Visibility"
    };

    public static XamlRefactoringResult Extract(XamlExtractInput input, string? name, string? folderPath, bool copyResources, CancellationToken token = default)
    {
        if (Analyze(input, token) is not { } analysis) return new(null, Refusal(input, token));
        if (analysis.Problems.FirstOrDefault(problem => problem.Stops) is { } stop) return new(null, stop.Message);
        var folder = folderPath is null ? input.Folders.FirstOrDefault() : input.Folders.FirstOrDefault(candidate => SamePath(candidate.Path, folderPath));
        if (folder is null) return new(null, "Choose one of the folders the form lists.");
        folder = WithPrefix(analysis, folder);
        name = name?.Trim();
        if (XamlExtractNames.Problem(name, folder) is { } problem) return new(null, problem);
        var xamlPath = System.IO.Path.Combine(folder.Path, name + ".xaml");
        var codePath = xamlPath + ".cs";
        var documents = new List<DocumentEdits>
        {
            Create(xamlPath, ControlXaml(analysis, folder.Namespace, name!, copyResources)),
            Create(codePath, ControlCode(analysis, folder.Namespace, name!)),
            Edit(input.Path, input.Text, input.Version, XamlRefactorings.ApplyEdits(input.Text, ViewEdits(analysis, folder, name!)))
        };
        if (input.ProjectFile is { } project)
        {
            try
            {
                var editor = new ProjectFileEditor(project.Path, project.Text);
                var context = project.EveryFile ? null : new ScaffoldProjectContext("", false, false, false, project.DefaultCompileItems, project.DefaultPageItems, true);
                if (editor.AddItems([xamlPath, codePath], project.EveryFile, context) is { } change) documents.Add(Edit(project.Path, project.Text, 0, change.After));
            }
            catch (XmlException exception)
            {
                return new(null, $"{System.IO.Path.GetFileName(project.Path)} could not be read: {exception.Message}");
            }
        }
        var warnings = analysis.Problems.Select(item => !copyResources && item.MessageWithoutCopy is { } other ? other : item.Message).Distinct().ToArray();
        return new(new WorkspaceEditResult(documents, warnings), null, Place(xamlPath, "", 0, 0, name));
    }

    private static bool SamePath(string first, string second) =>
        string.Equals(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(first)), System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(second)), StringComparison.OrdinalIgnoreCase);

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static DocumentEdits Create(string path, string text) => new(path, 0, [new TextEdit(0, 0, text)], Hash(""), Create: true);

    /// <summary>One edit that covers exactly what changed, so the review shows that.</summary>
    private static DocumentEdits Edit(string path, string before, long version, string after)
    {
        int prefix = 0;
        while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix]) prefix++;
        int suffix = 0;
        while (suffix < before.Length - prefix && suffix < after.Length - prefix && before[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
        return new(path, version, [new TextEdit(prefix, before.Length - prefix - suffix, after[prefix..(after.Length - suffix)])], Hash(before));
    }

    // ------------------------------------------------------------------ This view

    /// <summary>The attributes of the element that stay on the new tag: those that place it in its parent, and its name.</summary>
    private static IReadOnlyList<XamlSyntax.Attribute> Kept(Analysis analysis) => Outside(analysis).Kept;

    /// <summary>
    /// The attributes the new tag takes, and the attached placements that would read another DataContext there. A placement binding
    /// without a source reads the DataContext of the element it is set on. When the element sets its own, the DataContext goes to the
    /// new tag with them if it reads the same there; otherwise such bindings stay on the moved element, which is where layout
    /// properties still place it, and attached ones, which only work on the new tag, are returned as stuck.
    /// </summary>
    private static (IReadOnlyList<XamlSyntax.Attribute> Kept, IReadOnlyList<XamlSyntax.Attribute> Stuck, SourceLocation? Context) Outside(Analysis analysis)
    {
        var target = analysis.Target;
        var kept = Placing(analysis);
        var attribute = target.Attributes.FirstOrDefault(candidate => candidate.Name == "DataContext");
        var element = target.Children.FirstOrDefault(child => child.LocalName.EndsWith(".DataContext", StringComparison.Ordinal) && child.Namespace != Design);
        var bound = kept.Where(ReadsContext).ToArray();
        if ((attribute is null && element is null) || bound.Length == 0) return (kept, [], null);
        if (attribute is not null && element is null && SameOutside(analysis, attribute))
            return (target.Attributes.Where(candidate => ReferenceEquals(candidate, attribute) || kept.Any(other => ReferenceEquals(other, candidate))).ToArray(), [], null);
        var attached = bound.Where(candidate => SplitName(candidate.Name).Local.Contains('.')).ToArray();
        var inside = bound.Except(attached).ToArray();
        return (kept.Where(candidate => !inside.Any(other => ReferenceEquals(other, candidate))).ToArray(), attached,
            attribute is not null ? analysis.Place(attribute) : analysis.Place(element!));
    }

    /// <summary>A binding that reads the DataContext: one without an ElementName, a RelativeSource or a Source.</summary>
    private static bool ReadsContext(XamlSyntax.Attribute attribute) =>
        ParseExtension(attribute.Value.Text) is { } extension && SplitName(extension.Name) is ("", "Binding" or "BindingExtension")
        && extension.Argument("ElementName") is null && extension.Argument("RelativeSource") is null && extension.Argument("Source") is null;

    /// <summary>
    /// Whether the element's DataContext attribute gives the same value on the new tag: it reads nothing of the moved part, not
    /// the element itself, a name inside, a resource defined inside, or a templated parent.
    /// </summary>
    private static bool SameOutside(Analysis analysis, XamlSyntax.Attribute context)
    {
        var inside = new HashSet<string>(SelfAndDescendants(analysis.Target).Where(element => element.LocalName.EndsWith(".Resources", StringComparison.Ordinal))
            .SelectMany(Keyed).Select(entry => entry.Key), StringComparer.Ordinal);
        foreach (var extension in Extensions(context.Value.Text))
        {
            switch (SplitName(extension.Name).Local)
            {
                case "RelativeSource" or "RelativeSourceExtension":
                    if (Unquote((extension.Positional ?? extension.Argument("Mode"))?.Value ?? "") is "Self" or "TemplatedParent" or "PreviousData") return false;
                    break;
                case "StaticResource" or "StaticResourceExtension" or "DynamicResource" or "DynamicResourceExtension":
                    if (inside.Contains(Unquote((extension.Positional ?? extension.Argument("ResourceKey"))?.Value ?? ""))) return false;
                    break;
                case "TemplateBinding" or "TemplateBindingExtension":
                    return false;
                case "Reference" or "ReferenceExtension":
                    if (Named(analysis, Unquote((extension.Positional ?? extension.Argument("Name"))?.Value ?? ""))) return false;
                    break;
            }
            if (extension.Argument("ElementName") is { } name && Named(analysis, Unquote(name.Value))) return false;
        }
        return true;
    }

    /// <summary>Whether a name belongs to the moved part, the element itself included, or to nothing this view names.</summary>
    private static bool Named(Analysis analysis, string name) =>
        analysis.Elements.FirstOrDefault(element => NameOf(element)?.Value.Text.Trim() == name) is not { } named || analysis.InPart(named);

    /// <summary>Stops an attached placement bound to a DataContext the element sets, which on the new tag would read another one.</summary>
    private static void CheckPlacementContext(Analysis analysis)
    {
        var (_, stuck, context) = Outside(analysis);
        foreach (var attribute in stuck)
            analysis.Problems.Add(new($"{attribute.Name}=\"{attribute.Value.Text}\" reads the DataContext this <{analysis.Target.Name}> sets, but it only works on the new tag, "
                + "where it would read this view's DataContext instead. Give the binding a Source, an ElementName or a RelativeSource, or set the DataContext with a binding that reads nothing inside the element.",
                true, [analysis.Place(attribute), context!]));
    }

    /// <summary>The attributes that place the element in its parent, and its name.</summary>
    private static XamlSyntax.Attribute[] Placing(Analysis analysis)
    {
        var target = analysis.Target;
        // The panel whose attached properties place the element: its parent, or the parent of a property element it is in.
        var parent = target.Parent is { } direct && direct.LocalName.Contains('.') ? direct.Parent : target.Parent;
        var name = NameOf(target);
        return target.Attributes.Where(attribute =>
        {
            if (ReferenceEquals(attribute, name)) return true;
            var (prefix, local) = SplitName(attribute.Name);
            if (prefix.Length == 0 && (Placement.Contains(local) || local.StartsWith("Canvas.", StringComparison.Ordinal))) return true;
            int dot = local.IndexOf('.');
            return dot > 0 && parent is not null && SplitName(parent.Name) == (prefix, local[..dot]);
        }).ToArray();
    }

    private static string Written(string text, XamlSyntax.Attribute attribute)
    {
        var quote = attribute.ValueStart > 0 && text[attribute.ValueStart - 1] == '\'' ? '\'' : '"';
        return attribute.Name + "=" + quote + text[attribute.ValueStart..attribute.ValueEnd] + quote;
    }

    /// <summary>The element replaced by the new tag, and the tag's prefix declared on the root when nothing maps its namespace yet.</summary>
    private static List<TextEdit> ViewEdits(Analysis analysis, XamlExtractFolder folder, string name)
    {
        var target = analysis.Target;
        var tag = "<" + folder.Prefix + ":" + name + string.Concat(Kept(analysis).Select(attribute => " " + Written(analysis.Text, attribute))) + " />";
        var edits = new List<TextEdit> { new(target.Start, target.End - target.Start, tag) };
        if (folder.AddsPrefix) edits.Add(AddAttribute(analysis, analysis.Root, $"xmlns:{folder.Prefix}=\"clr-namespace:{folder.Namespace}\""));
        return edits;
    }

    /// <summary>The edit that adds an attribute at the end of a start tag, on its own line where the tag's attributes are one to a line.</summary>
    private static TextEdit AddAttribute(Analysis analysis, Element element, string attribute)
    {
        var text = analysis.Text;
        var last = element.Attributes.LastOrDefault();
        if (last is null) return new(element.NameStart + element.NameLength, 0, " " + attribute);
        int before = last.NameStart;
        while (before > 0 && char.IsWhiteSpace(text[before - 1])) before--;
        var leading = text[before..last.NameStart];
        return new(Math.Min(text.Length, last.ValueEnd + 1), 0, (leading.Contains('\n') ? leading : " ") + attribute);
    }

    /// <summary>The prefix the new tag gets: one in scope that maps the namespace already, else a new one that no element here declares.</summary>
    private static (string Prefix, bool Adds) PrefixFor(Analysis analysis, string ns)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var element = analysis.Target.Parent; element is not null; element = element.Parent)
            foreach (var attribute in element.Attributes.Where(attribute => attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal)))
            {
                var prefix = attribute.Name[6..];
                if (seen.Add(prefix) && MapsTo(attribute.Value.Text, ns, analysis.Input.AssemblyName)) return (prefix, false);
            }
        var taken = new HashSet<string>(analysis.Elements.SelectMany(element => element.Attributes).Where(attribute => attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal))
            .Select(attribute => attribute.Name[6..]), StringComparer.Ordinal) { "xml", "xmlns" };
        var own = analysis.Root.Attribute(Language, "Class")?.Value.Text is { } type && type.LastIndexOf('.') is var dot and > 0 ? type[..dot] : null;
        var last = new string(ns[(ns.LastIndexOf('.') + 1)..].Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();
        var stem = ns == own || last.Length == 0 || char.IsAsciiDigit(last[0]) ? "local" : last;
        if (!taken.Contains(stem)) return (stem, true);
        for (int number = 2; ; number++)
            if (!taken.Contains(stem + number)) return (stem + number, true);
    }

    /// <summary>Whether an xmlns value maps the CLR namespace <paramref name="ns"/> of this project: clr-namespace:N, or with this assembly named.</summary>
    private static bool MapsTo(string value, string ns, string assembly)
    {
        var parts = value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > 2 || !parts[0].StartsWith("clr-namespace:", StringComparison.Ordinal) || parts[0][14..].Trim() != ns) return false;
        if (parts.Length == 1) return true;
        return parts[1].StartsWith("assembly=", StringComparison.Ordinal) && (parts[1][9..].Trim() is var named && (named.Length == 0 || named.Equals(assembly, StringComparison.OrdinalIgnoreCase)));
    }

    // ------------------------------------------------------------------ The new control

    /// <summary>The whitespace a line starts with, up to <paramref name="position"/>.</summary>
    private static string LineIndent(string text, int position)
    {
        int start = position;
        while (start > 0 && text[start - 1] is not ('\n' or '\r')) start--;
        int end = start;
        while (end < position && text[end] is ' ' or '\t') end++;
        return text[start..end];
    }

    /// <summary>
    /// The xmlns declarations the moved markup needs from outside it, in the order this view declares them: the prefixes on its
    /// elements and attributes and those in its values, as markup extensions and type names write them. A prefix the moved markup
    /// declares itself needs nothing.
    /// </summary>
    private static List<(string Prefix, XamlSyntax.Attribute Declaration)> Declarations(IEnumerable<Element> blocks, XamlSyntax.Attribute? carried)
    {
        var found = new Dictionary<string, XamlSyntax.Attribute>(StringComparer.Ordinal);
        void Need(Element from, Element? block, string prefix)
        {
            if (prefix.Length == 0 || prefix is "xml" or "xmlns" || found.ContainsKey(prefix)) return;
            for (var element = from; element is not null; element = element.Parent)
            {
                if (element.Attribute("xmlns:" + prefix) is not { } declaration) continue;
                if (block is null || !Within(element, block)) found[prefix] = declaration;
                return;
            }
        }
        void Read(Element element, Element? block, XamlSyntax.Attribute attribute)
        {
            if (attribute.Name == "xmlns" || attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal)) return;
            Need(element, block, SplitName(attribute.Name).Prefix);
            foreach (Match match in PrefixInValue().Matches(attribute.Value.Text)) Need(element, block, match.Groups[1].Value);
        }
        foreach (var block in blocks)
            foreach (var element in SelfAndDescendants(block))
            {
                Need(element, block, SplitName(element.Name).Prefix);
                foreach (var attribute in element.Attributes) Read(element, block, attribute);
            }
        if (carried is not null) Read(carried.Owner, null, carried);
        return found.OrderBy(entry => entry.Value.NameStart).Select(entry => (entry.Key, entry.Value)).ToList();
    }

    private static bool Within(Element element, Element block)
    {
        for (var current = element; current is not null; current = current.Parent)
            if (ReferenceEquals(current, block)) return true;
        return false;
    }

    private static string ControlXaml(Analysis analysis, string ns, string name, bool copyResources)
    {
        string text = analysis.Text, newLine = analysis.NewLine, unit = analysis.Unit;
        var target = analysis.Target;
        var resources = copyResources ? analysis.Resources.Select(resource => resource.Definition).ToArray() : [];
        var declarations = Declarations([target, .. resources], analysis.DesignContext);
        var design = declarations.Where(entry => entry.Declaration.Value.Text == Design).Select(entry => entry.Prefix).ToList();
        // Design attributes need the compatibility namespace; the view's own declaration of it is used where it has one.
        if (design.Count > 0 && !declarations.Any(entry => entry.Declaration.Value.Text == Compatibility)
            && analysis.Root.Attributes.FirstOrDefault(attribute => attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal) && attribute.Value.Text == Compatibility) is { } own
            && !declarations.Any(entry => entry.Prefix == own.Name[6..]))
            declarations = [.. declarations.Append((Prefix: own.Name[6..], Declaration: own)).OrderBy(entry => entry.Declaration.NameStart)];
        var builder = new StringBuilder();
        builder.Append("<UserControl x:Class=\"").Append(ns).Append('.').Append(name).Append('"');
        void Line(string attribute) => builder.Append(newLine).Append(unit).Append(attribute);
        Line("xmlns=\"" + Presentation + "\"");
        Line("xmlns:x=\"" + Language + "\"");
        foreach (var (prefix, declaration) in declarations)
            if (!(prefix == "x" && declaration.Value.Text == Language)) Line(Written(text, declaration));
        if (design.Count > 0)
        {
            // What this view ignores, as far as the moved markup uses it, and the design prefixes.
            var ignorable = analysis.Root.Attribute(Compatibility, "Ignorable")?.Value.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(prefix => declarations.Any(entry => entry.Prefix == prefix)).ToList() ?? [];
            foreach (var prefix in design) if (!ignorable.Contains(prefix)) ignorable.Add(prefix);
            var compatibility = declarations.FirstOrDefault(entry => entry.Declaration.Value.Text == Compatibility).Prefix;
            if (compatibility is null)
            {
                compatibility = "mc";
                for (int number = 2; declarations.Any(entry => entry.Prefix == compatibility) || compatibility == "x"; number++) compatibility = "mc" + number;
                Line($"xmlns:{compatibility}=\"{Compatibility}\"");
            }
            Line($"{compatibility}:Ignorable=\"{string.Join(' ', ignorable)}\"");
        }
        if (analysis.DesignContext is { } context) Line(Written(text, context));
        builder.Append('>').Append(newLine);
        if (resources.Length > 0)
        {
            builder.Append(unit).Append("<UserControl.Resources>").Append(newLine);
            foreach (var resource in resources)
                builder.Append(unit + unit).Append(XamlRefactorings.Reindent(text[resource.Start..resource.End], LineIndent(text, resource.Start), unit + unit)).Append(newLine);
            builder.Append(unit).Append("</UserControl.Resources>").Append(newLine);
        }
        var removals = Kept(analysis).Select(attribute => XamlInspections.Removal(text, attribute)).Select(edit => edit with { Start = edit.Start - target.Start }).ToArray();
        var moved = XamlRefactorings.ApplyEdits(text[target.Start..target.End], removals);
        builder.Append(unit).Append(XamlRefactorings.Reindent(moved, LineIndent(text, target.Start), unit)).Append(newLine);
        builder.Append("</UserControl>").Append(newLine);
        return builder.ToString();
    }

    /// <summary>The code-behind, in the namespace style, indentation and line ends of this view's own code-behind.</summary>
    private static string ControlCode(Analysis analysis, string ns, string name)
    {
        var code = analysis.Input.CodeBehindText;
        var root = code is null ? null : CSharpSyntaxTree.ParseText(code, cancellationToken: analysis.Token).GetRoot(analysis.Token);
        bool fileScoped = root?.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<FileScopedNamespaceDeclarationSyntax>().Any() == true;
        string newLine = code is null ? analysis.NewLine : XamlInspections.NewLine(code), unit = code is null ? "    " : XamlRefactorings.IndentUnit(code);
        string indent = fileScoped ? "" : unit;
        var lines = new List<string> { "using System.Windows.Controls;", "" };
        if (fileScoped) lines.AddRange([$"namespace {ns};", ""]);
        else lines.AddRange([$"namespace {ns}", "{"]);
        lines.AddRange([
            $"{indent}public partial class {name} : UserControl",
            $"{indent}{{",
            $"{indent}{unit}public {name}()",
            $"{indent}{unit}{{",
            $"{indent}{unit}{unit}InitializeComponent();",
            $"{indent}{unit}}}",
            $"{indent}}}"]);
        if (!fileScoped) lines.Add("}");
        return string.Join(newLine, lines) + newLine;
    }
}
