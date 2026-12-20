using System.Xml;
using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// A project file that has to list the new files: a legacy project lists every file, and an SDK-style project that turned its
/// default Page or Compile items off lists those. <paramref name="EveryFile"/> is set for a legacy project.
/// </summary>
internal sealed record XamlExtractProjectFile(string Path, string Text, bool EveryFile, bool DefaultCompileItems = true, bool DefaultPageItems = true);

/// <summary>
/// What extract to UserControl reads: the view with its caret and selection, its code-behind, the folders the control can go to,
/// the project file when it lists files, and the project's types when they are known.
/// </summary>
internal sealed record XamlExtractInput(string Path, string Text, long Version, int Position, IReadOnlyList<XamlExtractFolder> Folders,
    int SelectionStart = 0, int SelectionLength = 0, string? CodeBehindPath = null, string? CodeBehindText = null,
    XamlExtractProjectFile? ProjectFile = null, string AssemblyName = "", Compilation? Compilation = null);

/// <summary>
/// Extract to UserControl. The plan finds the element, what stops the extraction (names the code-behind uses, event handlers, the
/// root, markup that does not parse) and what it endangers (names and ancestors across the new boundary, this view's resources);
/// the extraction writes the control's two files and replaces the element with the control's tag. Markup is moved as written.
/// </summary>
internal static partial class XamlExtractPlanner
{
    private const int MaximumText = 2_000_000;

    /// <summary>One reading of the view: the element, the part that moves, and what was found about it.</summary>
    private sealed class Analysis
    {
        public required XamlExtractInput Input { get; init; }
        public required string Text { get; init; }
        public required IReadOnlyList<Element> Elements { get; init; }
        public required Element Root { get; init; }
        public required Element Target { get; init; }
        public required CancellationToken Token { get; init; }
        public List<XamlExtractProblem> Problems { get; } = [];
        /// <summary>This view's resources the part needs, in the order the view declares them, with their keys.</summary>
        public List<(string Key, Element Definition)> Resources { get; } = [];
        /// <summary>The nearest d:DataContext above the part, carried onto the new control's root.</summary>
        public XamlSyntax.Attribute? DesignContext { get; set; }
        public string NewLine => field ??= XamlInspections.NewLine(Text);
        public string Unit => field ??= XamlRefactorings.IndentUnit(Text);
        public string Path => Input.Path;

        public bool InPart(Element element)
        {
            for (var current = element; current is not null; current = current.Parent)
                if (ReferenceEquals(current, Target)) return true;
            return false;
        }

        public SourceLocation Place(int start, int length, string? display = null) => XamlExtractPlanner.Place(Path, Text, start, length, display);
        public SourceLocation Place(XamlSyntax.Attribute attribute) => Place(attribute.NameStart, Math.Min(Text.Length, attribute.ValueEnd + 1) - attribute.NameStart);
        public SourceLocation Place(Element element) => Place(element.NameStart, element.NameLength);
    }

    public static XamlExtractPlan Plan(XamlExtractInput input, CancellationToken token = default)
    {
        if (Analyze(input, token) is not { } analysis) return new(Refusal(input, token));
        var folders = input.Folders.Select(folder => WithPrefix(analysis, folder)).ToArray();
        var target = analysis.Target;
        var line = analysis.Text.AsSpan(0, target.Start).Count('\n') + 1;
        return new(null, target.Name, line, XamlExtractNames.Suggest(NameOf(target)?.Value.Text, target.LocalName, folders.FirstOrDefault()),
            folders, analysis.Resources.Select(resource => resource.Key).ToArray(), analysis.Problems.ToArray(),
            input.ProjectFile is { } project ? System.IO.Path.GetFileName(project.Path) : null);
    }

    /// <summary>Why nothing can be offered at the caret, as the status bar says it.</summary>
    private static string Refusal(XamlExtractInput input, CancellationToken token)
    {
        if (input.Text.Length > MaximumText) return "This XAML file is too large to extract from.";
        var elements = XamlSyntax.Read(input.Text, token);
        if (input.SelectionLength > 0) return "Select one whole element, from its start tag to the end of its closing tag, to extract it.";
        return Find(input, elements) is { } element ? Unsuitable(element) ?? "Put the caret on an element's tag to extract it."
            : "Put the caret on an element's tag to extract it.";
    }

    /// <summary>Reads the view and checks everything the plan reports; null when there is no element here that can become a control.</summary>
    private static Analysis? Analyze(XamlExtractInput input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (input.Text.Length > MaximumText) return null;
        var elements = XamlSyntax.Read(input.Text, token);
        if (elements.FirstOrDefault(element => element.Parent is null) is not { } root) return null;
        if (Find(input, elements) is not { } target || Unsuitable(target) is not null) return null;
        var analysis = new Analysis { Input = input, Text = input.Text, Elements = elements, Root = root, Target = target, Token = token };
        if (ParseError(input.Text, token) is { } parse)
        {
            analysis.Problems.Add(new($"The XAML does not parse: {parse.Message} Fix it first.", true, [parse.Place(input.Path, input.Text)]));
            return analysis;
        }
        if (target.Parent is null)
            analysis.Problems.Add(new($"<{target.Name}> is the root of this file. Choose an element inside it.", true, [analysis.Place(target)]));
        if ((target.LookupNamespace("") ?? Presentation) != Presentation)
            analysis.Problems.Add(new("This view's default XML namespace is not WPF's, so the new control's markup could not be read the same. Extract from a view that uses WPF's.", true, [analysis.Place(root)]));
        CheckCodeBehind(analysis);
        CheckReferences(analysis);
        CheckPlacementContext(analysis);
        CollectResources(analysis);
        analysis.DesignContext = DesignContext(analysis);
        return analysis;
    }

    /// <summary>The element the selection covers exactly, apart from white space around it, or the element whose tag holds the caret.</summary>
    private static Element? Find(XamlExtractInput input, IReadOnlyList<Element> elements)
    {
        var text = input.Text;
        if (input.SelectionLength > 0)
        {
            int start = Math.Clamp(input.SelectionStart, 0, text.Length), end = Math.Clamp(input.SelectionStart + input.SelectionLength, start, text.Length);
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
            return elements.FirstOrDefault(element => element.Start == start && element.End == end && (element.IsClosed || element.EndTagStart is not null));
        }
        int position = Math.Clamp(input.Position, 0, text.Length);
        // The caret in a line's indentation means the element that line starts with.
        if (position < text.Length && XamlInspections.IndentBefore(text, position) is not null) while (position < text.Length && text[position] is ' ' or '\t') position++;
        return elements.LastOrDefault(candidate => position >= candidate.Start && position <= candidate.StartTagEnd)
            ?? elements.LastOrDefault(candidate => candidate.EndTagStart is { } close && position >= close && position <= candidate.End);
    }

    /// <summary>Elements that only describe other elements: resources, templates, triggers, layout definitions and text runs.</summary>
    private static readonly HashSet<string> NotVisual = new(StringComparer.Ordinal)
    {
        "Style", "DataTemplate", "ControlTemplate", "HierarchicalDataTemplate", "ItemsPanelTemplate", "ResourceDictionary", "Setter", "EventSetter",
        "Trigger", "DataTrigger", "MultiTrigger", "MultiDataTrigger", "EventTrigger", "Condition", "Storyboard", "BeginStoryboard", "VisualStateGroup",
        "VisualState", "VisualTransition", "RowDefinition", "ColumnDefinition", "Binding", "MultiBinding", "PriorityBinding", "Run", "LineBreak",
        "Span", "Bold", "Italic", "Underline", "Hyperlink", "InlineUIContainer", "Paragraph", "Section", "List", "ListItem", "Table", "Figure", "Floater",
        "BlockUIContainer", "GradientStop", "Setter.Value", "KeyBinding", "MouseBinding", "CommandBinding"
    };

    /// <summary>Why <paramref name="element"/> cannot become a UserControl at all; null when it can.</summary>
    private static string? Unsuitable(Element element)
    {
        if (element.LocalName.Contains('.')) return $"<{element.Name}> sets a property of its parent. Put the caret on an element inside it to extract that.";
        if (XamlSchemaService.IgnoredElement(element)) return $"<{element.Name}> is design-time or compatibility markup, which cannot become a UserControl.";
        if (NotVisual.Contains(element.LocalName)) return $"A {element.LocalName} cannot become a UserControl: only an element that is laid out on screen can.";
        for (var parent = element.Parent; parent is not null; parent = parent.Parent)
            if (parent.LocalName.EndsWith(".Resources", StringComparison.Ordinal) || parent.LocalName == "ResourceDictionary")
                return $"<{element.Name}> is a resource. Only an element in the view's content can become a UserControl.";
        return null;
    }

    private sealed record ParseFailure(string Message, int Line, int Column)
    {
        public SourceLocation Place(string path, string text)
        {
            int offset = 0;
            for (int line = 1; line < Line && offset >= 0; line++) offset = text.IndexOf('\n', offset) is var next and >= 0 ? next + 1 : -1;
            offset = offset < 0 ? text.Length : Math.Min(text.Length, offset + Math.Max(0, Column - 1));
            return XamlExtractPlanner.Place(path, text, offset, 0);
        }
    }

    private static ParseFailure? ParseError(string text, CancellationToken token)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read()) token.ThrowIfCancellationRequested();
            return null;
        }
        catch (XmlException exception)
        {
            var message = exception.Message;
            var cut = message.IndexOf(" Line ", StringComparison.Ordinal);
            return new(cut > 0 ? message[..cut] : message, exception.LineNumber, exception.LinePosition);
        }
    }

    /// <summary>The element's x:Name, or its Name.</summary>
    private static XamlSyntax.Attribute? NameOf(Element element) =>
        element.LocalName.Contains('.') ? null : element.Attribute(Language, "Name") ?? element.Attribute("Name");

    /// <summary>A place with its line, column and the text of its line, for the form to show and go to.</summary>
    internal static SourceLocation Place(string path, string text, int start, int length, string? display = null)
    {
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        int lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        if (start == 0) lineStart = 0;
        int lineEnd = text.IndexOf('\n', start);
        if (lineEnd < 0) lineEnd = text.Length;
        int line = text.AsSpan(0, start).Count('\n') + 1;
        return new(path, start, length, line, start - lineStart + 1, display, LineText: text[lineStart..lineEnd].Trim());
    }

    /// <summary>The folder with the prefix the new tag gets: an existing one that maps its namespace here, else a new one for the root.</summary>
    private static XamlExtractFolder WithPrefix(Analysis analysis, XamlExtractFolder folder)
    {
        var (prefix, adds) = PrefixFor(analysis, folder.Namespace);
        return folder with { Prefix = prefix, AddsPrefix = adds };
    }
}
