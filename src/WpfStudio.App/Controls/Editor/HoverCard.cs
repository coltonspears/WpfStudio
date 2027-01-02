using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using WpfStudio.App.Controls.Editor.Help;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.App.Controls.Editor;

/// <param name="DataTipValue">The debugger's value as a row that opens like a watch; shown in place of <paramref name="DataTip"/>.</param>
/// <param name="AddWatch">Adds the data tip's expression to the watches.</param>
/// <param name="Pin">Keeps the data tip's value on its line.</param>
internal sealed record HoverParts(QuickInfoResult? QuickInfo, string? DataTip, string? Xaml, IReadOnlyList<WorkspaceDiagnostic> Diagnostics,
    DebugVariableViewModel? DataTipValue = null, Func<string, Task>? AddWatch = null, HoverPin? Pin = null)
{
    /// <summary>The shape of XAML path markup under the pointer.</summary>
    public WpfStudio.App.Features.XamlColours.XamlGeometryShape? Geometry { get; init; }

    /// <summary>
    /// What extensions say: texts, Markdown and elements of the window.
    /// </summary>
    public IReadOnlyList<object> Others { get; init; } = [];

    public bool IsEmpty => QuickInfo is null && DataTipValue is null && string.IsNullOrWhiteSpace(DataTip) && string.IsNullOrWhiteSpace(Xaml) && Diagnostics.Count == 0 && Geometry is null
        && Others.Count == 0;
}

/// <summary>Whether the hovered expression is pinned to its line, and what changes that, answering whether it is pinned then.</summary>
internal sealed record HoverPin(bool IsPinned, Func<Task<bool>> ToggleAsync);

/// <summary>
/// The hover card: Quick Info for the symbol under the pointer (its classified signature, kind, documentation and
/// notes), the debugger's value while paused, XAML details, and the diagnostics at that position. Parts arrive at
/// different times and the open card is updated in place.
/// </summary>
internal sealed class HoverCard(TextEditor editor)
{
    public StackPanel Build(HoverParts parts)
    {
        var card = new StackPanel { MaxWidth = 640 };
        void Separate() { if (card.Children.Count > 0) card.Children.Add(new Border { Height = 1, Margin = new Thickness(-10, 8, -10, 8) }.WithResource(Border.BackgroundProperty, "BorderBrush")); }
        if (parts.QuickInfo is { } info) { AddQuickInfo(card, info); }
        if (parts.DataTipValue is { } value)
        {
            Separate();
            card.Children.Add(Caption("Value while paused"));
            card.Children.Add(DataTip(value, parts.AddWatch, parts.Pin));
        }
        else if (!string.IsNullOrWhiteSpace(parts.DataTip))
        {
            Separate();
            card.Children.Add(Caption("Value while paused"));
            card.Children.Add(Code(parts.DataTip!));
        }
        if (parts.Geometry is { } shape) { Separate(); card.Children.Add(WpfStudio.App.Features.XamlColours.XamlGeometryPreview.Build(shape)); }
        if (!string.IsNullOrWhiteSpace(parts.Xaml)) { Separate(); card.Children.Add(Prose(parts.Xaml!)); }
        if (parts.Diagnostics.Count > 0)
        {
            Separate();
            foreach (var diagnostic in parts.Diagnostics) card.Children.Add(DiagnosticRow(diagnostic));
        }
        foreach (var other in parts.Others)
        {
            Separate();
            card.Children.Add(HelpContent.ElementOf(other, editor));
        }
        return card;
    }

    private void AddQuickInfo(StackPanel card, QuickInfoResult info)
    {
        foreach (var section in info.Sections)
        {
            switch (section.Kind)
            {
                case "Description":
                    var header = new DockPanel();
                    if (KindLabel(info.Tags) is { } kind)
                    {
                        var chip = new Border { Padding = new Thickness(5, 0, 5, 1), CornerRadius = new CornerRadius(3), Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = kind.Text, FontSize = 10.5 }.WithResource(TextBlock.ForegroundProperty, kind.Brush) };
                        chip.SetResourceReference(Border.BackgroundProperty, "InlayHintBackgroundBrush");
                        DockPanel.SetDock(chip, Dock.Right);
                        header.Children.Add(chip);
                    }
                    header.Children.Add(Classified(section.Runs, code: true));
                    card.Children.Add(header);
                    break;
                case "DocumentationComments":
                    card.Children.Add(Spaced(Classified(section.Runs, code: false), 6));
                    break;
                case "ReturnsDocumentationComments": card.Children.Add(Labelled("Returns", section)); break;
                case "ValueDocumentationComments": card.Children.Add(Labelled("Value", section)); break;
                case "RemarksDocumentationComments": card.Children.Add(Labelled("Remarks", section)); break;
                case "Exception": card.Children.Add(Spaced(Muted(Classified(section.Runs, code: false)), 6)); break;
                default: // Type parameters, anonymous types, usage, captures and nullability notes.
                    card.Children.Add(Spaced(Muted(Classified(section.Runs, code: section.Kind is "TypeParameters" or "AnonymousTypes" or "Captures")), 4));
                    break;
            }
        }
    }

    private FrameworkElement Labelled(string label, QuickInfoSection section)
    {
        var block = Classified(section.Runs, code: false);
        block.Inlines.InsertBefore(block.Inlines.FirstInline, new Run(label + "  ") { FontWeight = FontWeights.SemiBold });
        return Spaced(block, 4);
    }

    /// <summary>Quick Info text with each part coloured like the editor colours it.</summary>
    private TextBlock Classified(IReadOnlyList<QuickInfoRun> runs, bool code)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (code) { block.FontFamily = editor.FontFamily; block.FontSize = Math.Max(11, editor.FontSize - 0.5); }
        else block.FontSize = Math.Max(11, editor.FontSize - 0.5);
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        foreach (var run in runs)
        {
            if (run.Tag == "LineBreak") { block.Inlines.Add(new LineBreak()); continue; }
            var inline = new Run(run.Text);
            if (TagBrush(run.Tag) is { } key) inline.SetResourceReference(TextElement.ForegroundProperty, key);
            block.Inlines.Add(inline);
        }
        return block;
    }

    private static string? TagBrush(string tag) => tag switch
    {
        "Keyword" => "SyntaxKeyword",
        "Class" or "Struct" or "Record" or "RecordStruct" or "Delegate" or "Module" or "ErrorType" => "SyntaxType",
        "Interface" => "SyntaxInterface",
        "Enum" => "SyntaxEnum",
        "TypeParameter" => "SyntaxTypeParameter",
        "Method" or "ExtensionMethod" => "SyntaxMethod",
        "Property" or "Field" or "Event" or "EnumMember" or "Constant" => "SyntaxMember",
        "Parameter" or "Local" or "RangeVariable" => "SyntaxParameter",
        "StringLiteral" => "SyntaxString",
        "NumericLiteral" => "SyntaxNumber",
        _ => null
    };

    /// <summary>"public method", "local", "class"… from Roslyn's glyph tags, coloured like that kind of symbol.</summary>
    private static (string Text, string Brush)? KindLabel(IReadOnlyList<string> tags)
    {
        if (Kind(tags) is not { } found) return null;
        var access = tags.FirstOrDefault(tag => tag is "Public" or "Protected" or "Private" or "Internal")?.ToLowerInvariant();
        return (access is null || found.Name is "local" or "parameter" or "range variable" or "type parameter" or "namespace" or "keyword" or "label"
            ? found.Name : access + " " + found.Name, found.Brush);
    }

    /// <summary>What kind of symbol Roslyn's glyph tags describe, and the brush the editor colours that kind with.</summary>
    internal static (string Name, string Brush)? Kind(IReadOnlyList<string> tags) =>
        tags.Select(tag => tag switch
        {
            "Class" => ("class", "SyntaxType"), "Structure" => ("struct", "SyntaxType"), "Record" => ("record", "SyntaxType"),
            "RecordStruct" => ("record struct", "SyntaxType"), "Delegate" => ("delegate", "SyntaxType"), "Module" => ("module", "SyntaxType"),
            "Interface" => ("interface", "SyntaxInterface"), "Enum" => ("enum", "SyntaxEnum"), "EnumMember" => ("enum member", "SyntaxMember"),
            "Method" => ("method", "SyntaxMethod"), "ExtensionMethod" => ("extension method", "SyntaxMethod"),
            "Property" => ("property", "SyntaxMember"), "Field" => ("field", "SyntaxMember"), "Event" => ("event", "SyntaxMember"),
            "Constant" => ("constant", "SyntaxMember"), "Local" => ("local", "SyntaxParameter"), "Parameter" => ("parameter", "SyntaxParameter"),
            "RangeVariable" => ("range variable", "SyntaxParameter"), "TypeParameter" => ("type parameter", "SyntaxTypeParameter"),
            "Namespace" => ("namespace", "TextBrush"), "Keyword" => ("keyword", "SyntaxKeyword"), "Operator" => ("operator", "SyntaxMethod"),
            "Label" => ("label", "TextBrush"), "Snippet" => ("snippet", "MutedBrush"),
            _ => ((string, string)?)null
        }).FirstOrDefault(found => found is not null);

    private FrameworkElement DiagnosticRow(WorkspaceDiagnostic diagnostic)
    {
        var (glyph, brush) = diagnostic.Severity switch
        {
            "Error" => ("Error", "DangerBrush"),
            "Warning" => ("Warning", "WarningBrush"),
            _ => ("Info", "AccentBrush")
        };
        var row = new DockPanel { Margin = new Thickness(0, 1, 0, 3) };
        var icon = new Glyph { Kind = glyph, Width = 14, Height = 14, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(Glyph.ForegroundProperty, brush);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = Math.Max(11, editor.FontSize - 0.5) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        if (!string.IsNullOrEmpty(diagnostic.Id))
        {
            var id = new Run(diagnostic.Id + "  ") { FontFamily = editor.FontFamily };
            id.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
            text.Inlines.Add(id);
        }
        text.Inlines.Add(new Run(diagnostic.Message));
        row.Children.Add(text);
        return row;
    }

    /// <summary>
    /// The value as a tree that opens like a watch, with buttons to watch the expression and copy the value. The rows are
    /// the debugger's own, so an open member stays open when the card is rebuilt as slower parts arrive.
    /// </summary>
    private StackPanel DataTip(DebugVariableViewModel value, Func<string, Task>? addWatch, HoverPin? pin)
    {
        var rowTemplate = new HierarchicalDataTemplate(typeof(DebugVariableViewModel)) { ItemsSource = new Binding(nameof(DebugVariableViewModel.Children)) };
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.AppendChild(Text(nameof(DebugVariableViewModel.Name), FontWeights.SemiBold, "TextBrush", new Thickness(0, 0, 8, 0)));
        row.AppendChild(Text(nameof(DebugVariableViewModel.Value), FontWeights.Normal, "TextBrush", new Thickness(0)));
        row.AppendChild(Text(nameof(DebugVariableViewModel.Type), FontWeights.Normal, "MutedBrush", new Thickness(8, 0, 0, 0)));
        rowTemplate.VisualTree = row;
        var itemStyle = new Style(typeof(TreeViewItem), editor.TryFindResource(typeof(TreeViewItem)) as Style);
        itemStyle.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty, new Binding(nameof(DebugVariableViewModel.IsExpanded)) { Mode = BindingMode.TwoWay }));
        var tree = new TreeView
        {
            ItemsSource = new[] { value }, ItemTemplate = rowTemplate, ItemContainerStyle = itemStyle, MaxHeight = 320, BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, FontFamily = editor.FontFamily, FontSize = Math.Max(11, editor.FontSize - 0.5)
        };
        AutomationProperties.SetName(tree, "Value of " + value.Name);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        if (addWatch is not null) actions.Children.Add(ActionButton("Add to watch", "Watch this expression in the Debugger pane", () => addWatch(value.Name)));
        if (pin is not null) actions.Children.Add(PinButton(pin));
        actions.Children.Add(ActionButton("Copy value", "Copy the value as shown", () => { ClipboardService.Shared.TrySetText(value.Value); return Task.CompletedTask; }));
        var panel = new StackPanel();
        panel.Children.Add(tree);
        panel.Children.Add(actions);
        return panel;

        static FrameworkElementFactory Text(string path, FontWeight weight, string brush, Thickness margin)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(path) { Mode = BindingMode.OneWay });
            text.SetValue(TextBlock.FontWeightProperty, weight);
            text.SetValue(FrameworkElement.MarginProperty, margin);
            text.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return text;
        }
    }

    private static Button PinButton(HoverPin pin)
    {
        Button button = null!;
        button = ActionButton("", "Show this value on its line whenever the debugger stops there", async () => Show(await pin.ToggleAsync()));
        Show(pin.IsPinned);
        return button;

        void Show(bool pinned)
        {
            var text = pinned ? "Unpin from line" : "Pin to line";
            button.Content = text;
            AutomationProperties.SetName(button, text);
        }
    }

    private static Button ActionButton(string text, string toolTip, Func<Task> action)
    {
        var button = new Button { Content = text, ToolTip = toolTip, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 1, 8, 1) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "QuietButton");
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => action().Forget(); // Adding a watch goes through the shell, which reports its own failures.
        return button;
    }

    private TextBlock Caption(string text) =>
        new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, 0, 0, 3) }.WithResource(TextBlock.ForegroundProperty, "MutedBrush");

    private TextBlock Code(string text) =>
        new TextBlock { Text = text, FontFamily = editor.FontFamily, FontSize = Math.Max(11, editor.FontSize - 0.5), TextWrapping = TextWrapping.Wrap }.WithResource(TextBlock.ForegroundProperty, "TextBrush");

    private TextBlock Prose(string text) =>
        new TextBlock { Text = text, FontSize = Math.Max(11, editor.FontSize - 0.5), TextWrapping = TextWrapping.Wrap }.WithResource(TextBlock.ForegroundProperty, "TextBrush");

    private static T Spaced<T>(T element, double top) where T : FrameworkElement { element.Margin = new Thickness(0, top, 0, 0); return element; }

    private static TextBlock Muted(TextBlock block)
    {
        block.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        block.FontSize = Math.Max(10.5, block.FontSize - 1);
        return block;
    }
}

internal static class FrameworkElementExtensions
{
    public static T WithResource<T>(this T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }
}
