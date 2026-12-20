using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Markdown;

namespace WpfStudio.App.Features.Documents;

/// <summary>
/// Builds the page a Markdown document describes, out of the styles in <c>MarkdownView.xaml</c>. Nothing is fetched from
/// the web: a picture there is shown as a link to it, so that opening a file tells nobody that it was opened.
/// </summary>
internal sealed class MarkdownRenderer(DocumentPreviewViewModel preview, FrameworkElement view)
{
    /// <summary>Wider pictures than this are kept smaller in memory: no page is that wide.</summary>
    private const int MaximumPictureWidth = 2000;
    /// <summary>Code longer than this is shown without colours.</summary>
    private const int MaximumColoredCode = 40_000;
    /// <summary>The space beside a cell's text and its border, as the cell style has them.</summary>
    private const double CellPadding = 21;

    /// <summary>What people call a language after a fence, where it is not the extension of its files.</summary>
    private static readonly Dictionary<string, string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = "cs", ["c#"] = "cs", ["javascript"] = "js", ["typescript"] = "js", ["ts"] = "js", ["jsonc"] = "json", ["powershell"] = "ps1", ["pwsh"] = "ps1",
        ["markdown"] = "md", ["tsql"] = "sql", ["msbuild"] = "csproj", ["xsl"] = "xml"
    };

    /// <summary>Languages the editor knows no files of, and AvalonEdit can colour all the same.</summary>
    private static readonly Dictionary<string, string> Definitions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["python"] = "Python", ["py"] = "Python", ["c"] = "C++", ["cpp"] = "C++", ["c++"] = "C++", ["h"] = "C++", ["java"] = "Java", ["vb"] = "VB", ["vbnet"] = "VB", ["php"] = "PHP",
        ["diff"] = "Patch", ["patch"] = "Patch"
    };

    /// <summary>Two pictures at a time: a folder of photographs would otherwise be decoded all at once.</summary>
    private static readonly SemaphoreSlim Decoding = new(2);

    private readonly ConcurrentDictionary<(string Path, DateTime Written), Task<Picture>> _pictures = new();
    private readonly List<(Table Table, double[] Natural)> _tables = [];

    private sealed record Picture(BitmapSource Source, double Width);

    /// <summary>The width text has on the page, which tables are fitted to.</summary>
    public double PageWidth
    {
        get;
        set
        {
            if (Math.Abs(value - field) < 0.5) return;
            field = value;
            // Tables that were since taken off the page have no parent.
            _tables.RemoveAll(entry => entry.Table.Parent is null);
            foreach (var (table, natural) in _tables) Fit(table, natural);
        }
    } = 600;

    public Block Create(MarkdownBlock block) => Create(block, isTight: false, depth: 0);

    private Block Create(MarkdownBlock block, bool isTight, int depth) => block switch
    {
        MarkdownHeading heading => Paragraph($"MarkdownHeading{heading.Level}", heading.Content),
        MarkdownParagraph paragraph => Paragraph(isTight ? "MarkdownTightParagraph" : "MarkdownParagraph", paragraph.Content),
        MarkdownCode code => Code(code),
        MarkdownQuote quote => Quote(quote, depth),
        MarkdownList list => List(list, depth),
        MarkdownTable table => Table(table),
        _ => Rule()
    };

    private T Styled<T>(T element, string style) where T : FrameworkContentElement
    {
        element.Style = (Style)view.FindResource(style);
        return element;
    }

    private Paragraph Paragraph(string style, IReadOnlyList<MarkdownInline> content)
    {
        var paragraph = Styled(new Paragraph(), style);
        Add(paragraph.Inlines, content, isLink: false);
        return paragraph;
    }

    private static BlockUIContainer Rule()
    {
        var line = new Border { Height = 1, Margin = new(0, 8, 0, 20), SnapsToDevicePixels = true };
        line.SetResourceReference(Border.BackgroundProperty, "StrongBorderBrush");
        return new(line);
    }

    private Section Quote(MarkdownQuote quote, int depth)
    {
        var section = Styled(new Section(), "MarkdownQuote");
        var (title, brush) = quote.Alert switch
        {
            "note" => ("Note", "AccentBrush"),
            "tip" => ("Tip", "SuccessBrush"),
            "important" => ("Important", "AccentBrush"),
            "warning" => ("Warning", "WarningBrush"),
            "caution" => ("Caution", "DangerBrush"),
            _ => ("", "")
        };
        if (title.Length > 0)
        {
            section.SetResourceReference(Block.BorderBrushProperty, brush);
            section.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
            var heading = Styled(new Paragraph(new Run(title)), "MarkdownTightParagraph");
            heading.FontWeight = FontWeights.SemiBold;
            heading.SetResourceReference(TextElement.ForegroundProperty, brush);
            section.Blocks.Add(heading);
        }
        foreach (var child in quote.Children) section.Blocks.Add(Create(child, isTight: false, depth));
        // The space below the last paragraph would lengthen the bar beside the quote.
        if (section.Blocks.LastBlock is { } last) last.Margin = new(0, 0, 0, 3);
        return section;
    }

    private List List(MarkdownList list, int depth)
    {
        var hasTasks = list.Items.Any(item => item.IsChecked is not null);
        var element = Styled(new List(), depth == 0 ? "MarkdownList" : "MarkdownNestedList");
        // Check boxes take the place of the markers. A list draws either one kind for all its items or none.
        element.MarkerStyle = hasTasks ? TextMarkerStyle.None : list.IsOrdered ? TextMarkerStyle.Decimal
            : (depth % 3) switch { 0 => TextMarkerStyle.Disc, 1 => TextMarkerStyle.Circle, _ => TextMarkerStyle.Box };
        if (list.IsOrdered) element.StartIndex = Math.Max(1, list.Start);
        foreach (var item in list.Items)
        {
            var entry = new ListItem();
            foreach (var child in item.Children) entry.Blocks.Add(Create(child, isTight: !list.IsLoose, depth + 1));
            if (entry.Blocks.Count == 0) entry.Blocks.Add(Styled(new Paragraph(), "MarkdownTightParagraph"));
            if (hasTasks && entry.Blocks.FirstBlock is Paragraph first)
            {
                var mark = new Run(item.IsChecked switch { true => "☑  ", false => "☐  ", null => "•  " }) { FontFamily = new("Segoe UI Symbol") };
                mark.SetResourceReference(TextElement.ForegroundProperty, item.IsChecked == true ? "AccentBrush" : "SubtleBrush");
                if (first.Inlines.FirstInline is { } start) first.Inlines.InsertBefore(start, mark); else first.Inlines.Add(mark);
            }
            element.ListItems.Add(entry);
        }
        return element;
    }

    // ------------------------------------------------------------------ Tables
    private Table Table(MarkdownTable source)
    {
        var table = Styled(new Table(), "MarkdownTable");
        foreach (var _ in source.Columns) table.Columns.Add(new());
        var group = new TableRowGroup();
        group.Rows.Add(Row(source.Header, "MarkdownHeaderCell"));
        foreach (var row in source.Rows) group.Rows.Add(Row(row, "MarkdownCell"));
        table.RowGroups.Add(group);
        double[] natural = [.. source.Columns.Select((_, column) => NaturalWidth(source, column))];
        _tables.Add((table, natural));
        Fit(table, natural);
        return table;

        TableRow Row(IReadOnlyList<IReadOnlyList<MarkdownInline>> cells, string style)
        {
            var row = new TableRow();
            for (var column = 0; column < cells.Count; column++)
            {
                var paragraph = new Paragraph { Margin = default };
                Add(paragraph.Inlines, cells[column], isLink: false);
                var cell = Styled(new TableCell(paragraph), style);
                cell.TextAlignment = source.Columns[column] switch { MarkdownAlignment.Center => TextAlignment.Center, MarkdownAlignment.Right => TextAlignment.Right, _ => TextAlignment.Left };
                row.Cells.Add(cell);
            }
            return row;
        }
    }

    /// <summary>How wide a column is when nothing in it wraps. Left alone, a page's table makes all its columns the same.</summary>
    private double NaturalWidth(MarkdownTable table, int column)
    {
        var texts = table.Rows.Select(row => MarkdownDocument.PlainText(row[column])).Append(MarkdownDocument.PlainText(table.Header[column])).OrderByDescending(text => text.Length).Take(3);
        // Measured as though all of it were bold, which leaves room for what is, and for code.
        var face = new Typeface((FontFamily)view.FindResource("UiFont"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var scale = VisualTreeHelper.GetDpi(view).PixelsPerDip;
        return CellPadding + 4 + texts.Max(text => new FormattedText(text.Length > 400 ? text[..400] : text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 14, Brushes.Black, scale).WidthIncludingTrailingWhitespace);
    }

    private void Fit(Table table, double[] natural)
    {
        var widths = FitColumns(natural, PageWidth - 1);
        for (var column = 0; column < widths.Length; column++) table.Columns[column].Width = new(widths[column]);
    }

    /// <summary>
    /// Every column at its natural width if they all fit. If not, the narrow ones keep theirs and the wide ones share what is
    /// left, since it is long text that can wrap.
    /// </summary>
    internal static double[] FitColumns(IReadOnlyList<double> natural, double available)
    {
        const double narrowest = 40;
        var widths = new double[natural.Count];
        var (left, open) = (available, natural.Count);
        foreach (var column in Enumerable.Range(0, natural.Count).OrderBy(column => natural[column]))
        {
            widths[column] = Math.Max(narrowest, Math.Min(natural[column], left / open--));
            left = Math.Max(0, left - widths[column]);
        }
        return widths;
    }

    // ------------------------------------------------------------------ Code
    /// <summary>Scrolls sideways only, with Shift and the wheel. The wheel alone is the page's: a plain scroll viewer would swallow it.</summary>
    private sealed class SidewaysScroller : ScrollViewer
    {
        public SidewaysScroller()
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Focusable = false;
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0 || ScrollableWidth <= 0) return;
            ScrollToHorizontalOffset(HorizontalOffset - e.Delta / 2.0);
            e.Handled = true;
        }
    }

    private BlockUIContainer Code(MarkdownCode code)
    {
        // Text on a page always wraps, which ruins code and diagrams, so this is a control of its own within the page.
        var text = new TextBlock { Style = (Style)view.FindResource("MarkdownCodeText") };
        Color(text.Inlines, code);
        var copy = new Button
        {
            Style = (Style)view.FindResource("IconButton"), Width = 26, Height = 26, Margin = new(4), Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Copy this code"
        };
        Ui.SetIcon(copy, "Copy");
        AutomationProperties.SetName(copy, "Copy this code");
        copy.Click += (_, _) => copy.ToolTip = ClipboardService.Shared.TrySetText(code.Text.Replace("\n", Environment.NewLine, StringComparison.Ordinal)) ? "Copied" : "Another program is using the clipboard. Try again.";
        var card = new Border { Style = (Style)view.FindResource("MarkdownCodeCard"), Child = new Grid { Children = { new SidewaysScroller { Content = text }, copy } } };
        card.MouseEnter += (_, _) =>
        {
            copy.Opacity = 1;
            copy.ToolTip = "Copy this code";
        };
        card.MouseLeave += (_, _) => copy.Opacity = 0;
        copy.GotKeyboardFocus += (_, _) => copy.Opacity = 1;
        copy.LostKeyboardFocus += (_, _) => copy.Opacity = card.IsMouseOver ? 1 : 0;
        return new(card) { Margin = new(0, 0, 0, 14) };
    }

    private static void Color(InlineCollection inlines, MarkdownCode code)
    {
        var text = code.Display;
        if (text.Length > MaximumColoredCode || Definition(code.Language) is not { } definition)
        {
            inlines.Add(new Run(text));
            return;
        }
        var document = new TextDocument(text);
        using var highlighter = new DocumentHighlighter(document, definition);
        for (var line = 1; line <= document.LineCount; line++)
        {
            if (line > 1) inlines.Add(new LineBreak());
            foreach (var run in highlighter.HighlightLine(line).ToRichText().CreateRuns()) inlines.Add(run);
        }
    }

    /// <summary>What colours a language, by whatever name it goes after a fence.</summary>
    internal static IHighlightingDefinition? Definition(string language) => language.Length == 0 ? null
        : Definitions.TryGetValue(language, out var name) ? SyntaxHighlightingSelector.Definition(name)
        : SyntaxHighlightingSelector.For("code." + Languages.GetValueOrDefault(language, language));

    // ------------------------------------------------------------------ Text
    private void Add(InlineCollection inlines, IReadOnlyList<MarkdownInline> content, bool isLink)
    {
        foreach (var inline in content)
            switch (inline)
            {
                case MarkdownText text:
                    inlines.Add(new Run(text.Text));
                    break;
                case MarkdownCodeSpan code:
                    inlines.Add(Styled(new Run(code.Text), "MarkdownCodeSpan"));
                    break;
                case MarkdownLineBreak:
                    inlines.Add(new LineBreak());
                    break;
                case MarkdownEmphasis emphasis:
                    var span = new Span();
                    if (emphasis.Style == MarkdownStyle.Bold) span.FontWeight = FontWeights.SemiBold;
                    else if (emphasis.Style == MarkdownStyle.Italic) span.FontStyle = FontStyles.Italic;
                    else span.TextDecorations = TextDecorations.Strikethrough;
                    Add(span.Inlines, emphasis.Content, isLink);
                    inlines.Add(span);
                    break;
                // A page cannot hold a link within a link.
                case MarkdownLink link when isLink:
                    Add(inlines, link.Content, isLink);
                    break;
                case MarkdownLink link:
                    inlines.Add(Link(link.Target, link.Title, link.Content));
                    break;
                case MarkdownImage image:
                    inlines.Add(Image(image, isLink));
                    break;
            }
    }

    private Span Link(string target, string title, IReadOnlyList<MarkdownInline> content)
    {
        var tip = title.Length > 0 ? $"{title}\n{target}" : target;
        if (MarkdownTarget.Resolve(preview.DocumentPath, target).Kind == MarkdownTargetKind.None)
        {
            // It leads nowhere that can be opened, so it does not look as if it did.
            var text = new Span { ToolTip = tip.Length > 0 ? tip : null };
            Add(text.Inlines, content, isLink: true);
            return text;
        }
        var link = Styled(new Hyperlink { ToolTip = tip }, "MarkdownLink");
        Add(link.Inlines, content, isLink: true);
        link.Click += (_, _) => preview.Follow(target);
        return link;
    }

    // ------------------------------------------------------------------ Pictures
    private Inline Image(MarkdownImage image, bool isLink)
    {
        var target = MarkdownTarget.Resolve(preview.DocumentPath, image.Source);
        var name = image.Description.Length > 0 ? image.Description : Path.GetFileName(target.Value) is { Length: > 0 } file ? file : "image";
        if (target.Kind == MarkdownTargetKind.Web)
            return isLink ? new Run(name) : Link(image.Source, "Pictures from the web are not loaded. Click to open it in the browser.", [new MarkdownText(name)]);
        if (target.Kind != MarkdownTargetKind.File) return Missing(name, image.Source);

        var picture = new Image { Stretch = Stretch.Uniform, ToolTip = image.Title.Length > 0 ? image.Title : null, SnapsToDevicePixels = true };
        AutomationProperties.SetName(picture, name);
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var place = new Span(new InlineUIContainer(picture) { BaselineAlignment = BaselineAlignment.Bottom });
        ShowAsync(picture, place, target.Value, name, image.Width).Forget(fault => place.ToolTip = fault.Message);
        return place;
    }

    private async Task ShowAsync(Image picture, Span place, string path, string name, double? width)
    {
        Picture loaded;
        try
        {
            loaded = await PictureAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            place.Inlines.Clear();
            place.Inlines.Add(Missing(name, ex is FileNotFoundException or DirectoryNotFoundException ? $"{path}\nThe file does not exist." : $"{path}\n{ex.Message}"));
            return;
        }
        picture.Source = loaded.Source;
        picture.Width = width ?? loaded.Width;
        picture.SetBinding(FrameworkElement.MaxWidthProperty, new System.Windows.Data.Binding(nameof(MarkdownView.PageWidth)) { Source = view });
    }

    /// <summary>A picture that was already read for this page, or else its file's.</summary>
    private async Task<Picture> PictureAsync(string path)
    {
        // The time is part of the key, so a picture that was saved again is read again the next time its text is drawn.
        var key = (path, await Task.Run(() => File.GetLastWriteTimeUtc(path)));
        var loading = _pictures.GetOrAdd(key, _ => Task.Run(() => LoadAsync(path)));
        try
        {
            return await loading;
        }
        // Kept, a failure would outlast its cause: a file that another program had locked has the same time afterwards.
        catch
        {
            _pictures.TryRemove(new(key, loading));
            throw;
        }
    }

    private static async Task<Picture> LoadAsync(string path)
    {
        await Decoding.WaitAsync().ConfigureAwait(false);
        try
        {
            var file = ImageFile.Read(path);
            var source = file.Decode(file.Frames[0]);
            double width = source.PixelWidth;
            if (width > MaximumPictureWidth)
            {
                var scale = MaximumPictureWidth / width;
                source = new CachedBitmap(new TransformedBitmap(source, new ScaleTransform(scale, scale)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                source.Freeze();
            }
            return new(source, width);
        }
        finally
        {
            Decoding.Release();
        }
    }

    private static Run Missing(string name, string reason)
    {
        var run = new Run($"[{name}]") { ToolTip = reason };
        run.SetResourceReference(TextElement.ForegroundProperty, "SubtleBrush");
        return run;
    }
}
