using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// Sets an editor up the way its extension wants it. For the editors of files it is the user who decides.
/// </summary>
internal sealed class GuestOptions : IDisposable
{
    private readonly EditorView _view;
    private readonly IEditorOptions _options;

    /// <summary>
    /// Begins to follow the options.
    /// </summary>
    /// <param name="view">The editor.</param>
    public GuestOptions(EditorView view)
    {
        _view = view;
        _options = view.Options;
        _options.OptionChanged += OnOptionChanged;
        Apply();
    }

    /// <summary>
    /// Brings the editor in line with its options.
    /// </summary>
    public void Apply()
    {
        var editor = _view.Editor;
        editor.ShowLineNumbers = _options.GetOptionValue(DefaultTextViewHostOptions.LineNumberMarginId);
        editor.VerticalScrollBarVisibility = BarOf(DefaultTextViewHostOptions.VerticalScrollBarId);
        editor.HorizontalScrollBarVisibility = BarOf(DefaultTextViewHostOptions.HorizontalScrollBarId);
        editor.WordWrap = _options.GetOptionValue(DefaultTextViewOptions.WordWrapStyleId).HasFlag(WordWrapStyles.WordWrap);
        editor.IsReadOnly = _options.GetOptionValue(DefaultTextViewOptions.ViewProhibitUserInputId);
        editor.TextArea.OverstrikeMode = _options.GetOptionValue(DefaultTextViewOptions.OverwriteModeId);

        var details = editor.Options;
        details.ShowSpaces = _options.GetOptionValue(DefaultTextViewOptions.UseVisibleWhitespaceId);
        details.ShowTabs = details.ShowSpaces;
        details.EnableVirtualSpace = _options.GetOptionValue(DefaultTextViewOptions.UseVirtualSpaceId);
        details.EnableTextDragDrop = _options.GetOptionValue(DefaultTextViewOptions.DragDropEditingId);
        details.HighlightCurrentLine = _options.GetOptionValue(DefaultTextViewOptions.EnableHighlightCurrentLineId);
        details.ConvertTabsToSpaces = _options.GetOptionValue(DefaultOptions.ConvertTabsToSpacesOptionId);
        details.IndentationSize = Math.Max(1, _options.GetOptionValue(DefaultOptions.IndentSizeOptionId));
        ShowGlyphs(_options.GetOptionValue(DefaultTextViewHostOptions.GlyphMarginId) ? Visibility.Visible : Visibility.Collapsed);
    }

    /// <inheritdoc/>
    public void Dispose() => _options.OptionChanged -= OnOptionChanged;

    private void OnOptionChanged(object? sender, EditorOptionChangedEventArgs e) => Apply();

    private ScrollBarVisibility BarOf(EditorOptionKey<bool> option) => _options.GetOptionValue(option) ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;

    private void ShowGlyphs(Visibility visibility)
    {
        if (_view.Properties.TryGetProperty<IWpfTextViewHost>(typeof(IWpfTextViewHost), out var host) && host.GetTextViewMargin(PredefinedMarginNames.Glyph) is { } margin)
        {
            margin.VisualElement.Visibility = visibility;
        }
    }
}
