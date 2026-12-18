using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.Api.GraphQL;

namespace WpfStudio.App.Features.Api;

/// <summary>GraphQL colours for the query editor, from the theme's syntax brushes so they follow light and dark.</summary>
internal static class GraphQLHighlighting
{
    private static IHighlightingDefinition? _definition;

    public static IHighlightingDefinition Definition
    {
        get
        {
            if (_definition is not null) return _definition;
            using var reader = XmlReader.Create(new StringReader(Xshd));
            var definition = HighlightingLoader.Load(reader, HighlightingManager.Instance);
            foreach (var color in definition.NamedHighlightingColors)
                color.Foreground = new ThemeBrush(color.Name switch
                {
                    "Comment" => "SyntaxComment", "String" => "SyntaxString", "Number" => "SyntaxNumber", "Variable" => "SyntaxAttribute", "Type" => "SyntaxType", _ => "SyntaxKeyword",
                });
            return _definition = definition;
        }
    }

    private sealed class ThemeBrush(string key) : HighlightingBrush
    {
        public override Brush GetBrush(ITextRunConstructionContext context) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.SteelBlue;
    }

    private const string Xshd = """
        <SyntaxDefinition name="GraphQL" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" />
          <Color name="String" />
          <Color name="Number" />
          <Color name="Variable" />
          <Color name="Type" />
          <Color name="Keyword" />
          <RuleSet>
            <Span color="Comment" begin="\#" />
            <Span color="String" multiline="true" begin="&quot;&quot;&quot;" end="&quot;&quot;&quot;" />
            <Span color="String" begin="&quot;" end="&quot;"><RuleSet><Span begin="\\" end="." /></RuleSet></Span>
            <Keywords color="Keyword">
              <Word>query</Word><Word>mutation</Word><Word>subscription</Word><Word>fragment</Word><Word>on</Word>
              <Word>true</Word><Word>false</Word><Word>null</Word>
            </Keywords>
            <Rule color="Variable">\$[_A-Za-z][_0-9A-Za-z]*</Rule>
            <Rule color="Type">@[_A-Za-z][_0-9A-Za-z]*</Rule>
            <Rule color="Number">-?\b[0-9]+(\.[0-9]+)?([eE][+-]?[0-9]+)?\b</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;
}

/// <summary>An entry of the query editor's completion list: name, its type in grey, and its description beside it.</summary>
internal sealed class GraphQLCompletionData(GraphQLCompletionItem item) : ICompletionData
{
    public ImageSource? Image => null;
    public string Text => item.Label;
    public object Content => item.Detail.Length == 0 ? item.Label : item.Label + "   " + item.Detail;
    public object Description => item.Description.Length == 0 ? KindName : item.Description;
    public double Priority => item.IsDeprecated ? -1 : 0;

    private string KindName => item.Kind switch
    {
        GraphQLCompletionKind.Field => "Field", GraphQLCompletionKind.Argument => "Argument", GraphQLCompletionKind.InputField => "Input field",
        GraphQLCompletionKind.EnumValue => "Enum value", GraphQLCompletionKind.Variable => "Variable", GraphQLCompletionKind.Fragment => "Fragment",
        GraphQLCompletionKind.Type => "Type", GraphQLCompletionKind.Directive => "Directive", _ => "Keyword",
    };

    // The rest of the word after the caret goes too, so choosing an entry in the middle of a name replaces the name.
    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        var document = textArea.Document;
        int end = completionSegment.EndOffset;
        while (end < document.TextLength && GraphQLLexer.IsNamePart(document.GetCharAt(end))) end++;
        document.Replace(completionSegment.Offset, end - completionSegment.Offset, item.InsertText);
    }
}

/// <summary>Underlines the query's problems: red for errors, amber for warnings such as an unused variable.</summary>
internal sealed class GraphQLSquiggles(FrameworkElement owner) : IBackgroundRenderer
{
    private Pen? _error, _warning;
    private Brush? _errorBrush, _warningBrush;

    public IReadOnlyList<GraphQLDiagnostic> Diagnostics { get; set; } = [];
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!textView.VisualLinesValid || textView.Document is not { } document || Diagnostics.Count == 0 || document.TextLength == 0) return;
        foreach (var diagnostic in Diagnostics)
        {
            // A problem at the very end (an unclosed brace) is drawn under the last character.
            var start = Math.Clamp(diagnostic.Start, 0, document.TextLength - 1);
            var segment = new TextSegment { StartOffset = start, Length = Math.Clamp(diagnostic.Length, 1, document.TextLength - start) };
            var pen = diagnostic.Severity == GraphQLSeverity.Error ? PenFor("DangerBrush", ref _error, ref _errorBrush) : PenFor("WarningBrush", ref _warning, ref _warningBrush);
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
            {
                // A wavy line, as in the code editor's diagnostics.
                var geometry = new StreamGeometry();
                using (var context = geometry.Open())
                {
                    var y = rect.Bottom - 1;
                    context.BeginFigure(new Point(rect.Left, y), false, false);
                    for (double x = rect.Left; x < rect.Right; x += 2)
                        context.LineTo(new Point(Math.Min(x + 2, rect.Right), ((int)((x - rect.Left) / 2) % 2 == 0) ? y - 2 : y), true, false);
                }
                geometry.Freeze();
                drawingContext.DrawGeometry(null, pen, geometry);
            }
        }
    }

    // The brush can change with the theme; the pen is rebuilt when it does.
    private Pen PenFor(string key, ref Pen? pen, ref Brush? brush)
    {
        var current = owner.TryFindResource(key) as Brush ?? Brushes.IndianRed;
        if (pen is null || !ReferenceEquals(current, brush))
        {
            brush = current;
            pen = new Pen(current, 1);
            pen.Freeze();
        }
        return pen;
    }

    public GraphQLDiagnostic? At(int offset) =>
        Diagnostics.FirstOrDefault(diagnostic => offset >= diagnostic.Start && offset <= diagnostic.Start + Math.Max(1, diagnostic.Length));
}
