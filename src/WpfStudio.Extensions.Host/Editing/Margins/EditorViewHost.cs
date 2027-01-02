using System.Windows.Controls;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Margins;

/// <summary>
/// An editor together with what is at its edges.
/// </summary>
internal sealed class EditorViewHost : IWpfTextViewHost, IDisposable
{
    private static readonly string[] s_edges = [PredefinedMarginNames.Left, PredefinedMarginNames.Right, PredefinedMarginNames.Top, PredefinedMarginNames.Bottom];

    private readonly EditorView _view;
    private readonly EditorSite _site;
    private readonly Dictionary<string, EdgeStrip> _strips = [];

    /// <summary>
    /// Puts at the edges what extensions have for this editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="site">What is around the editor. It has the strips that aren't inside of it.</param>
    /// <param name="parts">What the editor's parts need of others.</param>
    /// <param name="guests">The parts of extensions.</param>
    public EditorViewHost(EditorView view, EditorSite site, ViewParts parts, ViewGuests guests)
    {
        _view = view;
        _site = site;
        view.Closed += OnClosed;
        if (guests.Make(guests.Glyphs, view, provider => provider).Count > 0)
        {
            StripAt(PredefinedMarginNames.Left).Add(PredefinedMarginNames.Glyph, new GlyphMargin(view, this, parts, guests));
        }

        foreach (var edge in s_edges)
        {
            var providers = guests.Margins.Where(provider => EdgeStrip.EdgeOf(provider.Metadata.Edge) == edge).ToList();
            AddAll(edge, view, guests, providers);
        }
    }

    /// <inheritdoc/>
    public event EventHandler? Closed;

    /// <inheritdoc/>
    public bool IsClosed => _view.IsClosed;

    /// <inheritdoc/>
    public IWpfTextView TextView => _view;

    /// <inheritdoc/>
    public Control HostControl => _site.Frame ?? _view.Editor;

    /// <inheritdoc/>
    public void Close() => _view.Close();

    /// <inheritdoc/>
    public IWpfTextViewMargin? GetTextViewMargin(string marginName) =>
        _strips.Values.Select(strip => strip.GetTextViewMargin(marginName)).FirstOrDefault(margin => margin is not null) as IWpfTextViewMargin;

    /// <summary>
    /// Adds a margin that an extension of the newer model has made.
    /// </summary>
    /// <param name="container">Where it wants to be.</param>
    /// <param name="margin">The margin.</param>
    public void Add(string container, ElementMargin margin) => StripAt(EdgeStrip.EdgeOf(container)).Add(margin.Name, margin);

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var strip in _strips.Values)
        {
            _view.Area.LeftMargins.Remove(strip);
            _site.Surroundings?.Children.Remove(strip);
            strip.Dispose();
        }

        _strips.Clear();
    }

    private void AddAll(string edge, EditorView view, ViewGuests guests, List<Lazy<IWpfTextViewMarginProvider, PartInfo>> providers)
    {
        foreach (var provider in providers.Where(provider => provider.Metadata.Fits(view)))
        {
            var strip = StripAt(edge);
            if (guests.Make([provider], view, maker => maker.CreateMargin(this, strip)) is [{ } margin])
            {
                strip.Add(provider.Metadata.Name, margin);
            }
        }
    }

    private EdgeStrip StripAt(string edge)
    {
        if (_strips.TryGetValue(edge, out var strip))
        {
            return strip;
        }

        strip = new EdgeStrip(edge);
        _strips.Add(edge, strip);
        if (edge == PredefinedMarginNames.Left)
        {
            _view.Area.LeftMargins.Add(strip);
        }
        else if (_site.Surroundings is { } surroundings)
        {
            DockPanel.SetDock(strip, Enum.Parse<Dock>(edge));
            surroundings.Children.Insert(0, strip);
        }

        return strip;
    }

    private void OnClosed(object? sender, EventArgs e) => Closed?.Invoke(this, EventArgs.Empty);
}
