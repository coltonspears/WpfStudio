using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Input;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Margins;

/// <summary>
/// The signs that extensions draw next to lines.
/// </summary>
internal sealed class GlyphMargin : Canvas, IWpfTextViewMargin
{
    private const double Side = 17;

    private readonly EditorView _view;
    private readonly ViewParts _parts;
    private readonly ITagAggregator<IGlyphTag> _tags;
    private readonly List<GlyphSource> _sources = [];
    private readonly IDisposable _mouse;

    /// <summary>
    /// Begins to draw.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="host">The editor with its edges.</param>
    /// <param name="parts">Has the tags.</param>
    /// <param name="guests">The parts of extensions.</param>
    public GlyphMargin(EditorView view, IWpfTextViewHost host, ViewParts parts, ViewGuests guests)
    {
        _view = view;
        _parts = parts;
        Width = Side;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        foreach (var provider in Orderer.Order(guests.Glyphs))
        {
            if (guests.Make([provider], view, maker => maker.GetGlyphFactory(view, this)) is [{ } factory])
            {
                _sources.Add(new GlyphSource(provider.Metadata.Tags, factory));
            }
        }

        _mouse = MouseEvents.Relay(this, guests.Make(guests.GlyphMice, view, maker => maker.GetAssociatedMouseProcessor(host, this)), parts.Guard);
        _tags = parts.Tags.CreateTagAggregator<IGlyphTag>(view);
        _tags.BatchedTagsChanged += OnTagsChanged;
        view.LayoutChanged += OnLayoutChanged;
    }

    /// <inheritdoc/>
    public FrameworkElement VisualElement => this;

    /// <inheritdoc/>
    public double MarginSize => ActualWidth;

    /// <inheritdoc/>
    public bool Enabled => true;

    /// <inheritdoc/>
    public ITextViewMargin? GetTextViewMargin(string marginName) => marginName == PredefinedMarginNames.Glyph ? this : null;

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.LayoutChanged -= OnLayoutChanged;
        _tags.BatchedTagsChanged -= OnTagsChanged;
        _tags.Dispose();
        _mouse.Dispose();
    }

    private void OnLayoutChanged(object? sender, TextViewLayoutChangedEventArgs e) => Draw();

    private void OnTagsChanged(object? sender, BatchedTagsChangedEventArgs e) => Draw();

    private void Draw()
    {
        Children.Clear();
        if (_view.IsClosed || _view.Text.Link.IsBehind)
        {
            return;
        }

        foreach (var line in _view.TextViewLines.WpfTextViewLines)
        {
            Draw(line);
        }
    }

    private void Draw(IWpfTextViewLine line)
    {
        var shown = new HashSet<IGlyphFactory>();
        foreach (var tag in _tags.GetTags(line.ExtentAsMappingSpan))
        {
            // A sign stands at the line where its text begins.
            if (tag.Span.Start.GetPoint(_view.TextBuffer, PositionAffinity.Predecessor) is not { } start || !line.ContainsBufferPosition(start))
            {
                continue;
            }

            foreach (var source in _sources.Where(source => source.Tags.Any(type => type.IsInstanceOfType(tag.Tag)) && shown.Add(source.Factory)))
            {
                if (_parts.Guard.CallExtensionPoint(source.Factory, () => source.Factory.GenerateGlyph(line, tag.Tag), null) is { } glyph)
                {
                    SetTop(glyph, line.TextTop - _view.ViewportTop);
                    Children.Add(glyph);
                }
            }
        }
    }

    private sealed record GlyphSource(IReadOnlyList<Type> Tags, IGlyphFactory Factory);
}
