using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Editing.Defaults;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Sessions;

/// <summary>
/// Tells extensions how the user has set up the editor: the width of a tab, the conventions of the project, and the font.
/// </summary>
internal sealed class ViewSettings : IDisposable
{
    private readonly EditorView _view;
    private readonly IIdeDocument _document;
    private readonly IClassificationFormatMap _looks;
    private readonly TextEditorOptions _options;

    /// <summary>
    /// Tells them for the first time.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="document">The file in it.</param>
    /// <param name="looks">The looks of text.</param>
    public ViewSettings(EditorView view, IIdeDocument document, IClassificationFormatMapService looks)
    {
        _view = view;
        _document = document;
        _looks = looks.GetClassificationFormatMap(view);
        _options = view.Area.Options;
        _options.PropertyChanged += OnOptionChanged;
        view.LayoutChanged += OnLayoutChanged;
        ReadOptions();
        ReadConventions();
        ReadFont();
    }

    /// <summary>
    /// Tells them what the <c>.editorconfig</c> files say now.
    /// </summary>
    public void ReadConventions() => _view.Options.SetOptionValue(
        CodingConventions.OptionId,
        _document.Conventions.ToDictionary(setting => setting.Key, setting => (object)setting.Value, StringComparer.OrdinalIgnoreCase));

    /// <inheritdoc/>
    public void Dispose()
    {
        _options.PropertyChanged -= OnOptionChanged;
        _view.LayoutChanged -= OnLayoutChanged;
    }

    private void OnOptionChanged(object? sender, PropertyChangedEventArgs e) => ReadOptions();

    private void OnLayoutChanged(object? sender, TextViewLayoutChangedEventArgs e) => ReadFont();

    private void ReadOptions()
    {
        var options = _view.Options;
        options.SetOptionValue(DefaultOptions.TabSizeOptionId, _options.IndentationSize);
        options.SetOptionValue(DefaultOptions.IndentSizeOptionId, _options.IndentationSize);
        options.SetOptionValue(DefaultOptions.ConvertTabsToSpacesOptionId, _options.ConvertTabsToSpaces);
        options.SetOptionValue(DefaultTextViewOptions.ViewProhibitUserInputId, _view.Editor.IsReadOnly);
    }

    private void ReadFont()
    {
        var area = _view.Area;
        var look = TextFormattingRunProperties.CreateTextFormattingRunProperties(
            area.Foreground,
            background: null,
            new Typeface(area.FontFamily, area.FontStyle, area.FontWeight, area.FontStretch),
            area.FontSize,
            area.FontSize,
            textDecorations: null,
            textEffects: null,
            CultureInfo.CurrentUICulture);
        if (!_looks.DefaultTextProperties.Equals(look))
        {
            _looks.DefaultTextProperties = look;
        }
    }
}
