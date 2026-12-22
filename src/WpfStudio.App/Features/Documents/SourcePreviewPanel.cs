using System.Windows;
using System.Windows.Controls;
using WpfStudio.Core;

namespace WpfStudio.App.Features.Documents;

/// <summary>
/// An editor, a splitter and the rendered view of its text, in that order, of which it shows what its mode asks for. Where
/// the user dragged the splitter is kept while one of the two is hidden.
/// </summary>
public sealed class SourcePreviewPanel : Grid
{
    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(nameof(Mode), typeof(DocumentLayout), typeof(SourcePreviewPanel),
        new FrameworkPropertyMetadata(DocumentLayout.Source, (owner, _) => ((SourcePreviewPanel)owner).ShowMode()));

    private const int Parts = 3;
    private const double Narrowest = 120;
    private DocumentLayout _shown = DocumentLayout.Split;
    private GridLength _source = new(1, GridUnitType.Star), _preview = new(1, GridUnitType.Star);

    public SourcePreviewPanel()
    {
        ColumnDefinitions.Add(new());
        ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        ColumnDefinitions.Add(new());
    }

    public DocumentLayout Mode
    {
        get => (DocumentLayout)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    // A grid counts as initialized from its first column on, long before its children are there.
    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        if (Children.Count != Parts) return;
        for (var index = 0; index < Parts; index++) SetColumn(Children[index], index);
        ShowMode();
    }

    private void ShowMode()
    {
        if (Children.Count != Parts) return;
        if (_shown == DocumentLayout.Split) (_source, _preview) = (ColumnDefinitions[0].Width, ColumnDefinitions[2].Width);
        _shown = Mode;
        Place(0, Mode != DocumentLayout.Preview, _source);
        Place(2, Mode != DocumentLayout.Source, _preview);
        Children[1].Visibility = Mode == DocumentLayout.Split ? Visibility.Visible : Visibility.Collapsed;

        void Place(int column, bool isShown, GridLength width)
        {
            var definition = ColumnDefinitions[column];
            // Alone it takes the whole width, whatever its share was.
            definition.Width = !isShown ? new(0) : Mode == DocumentLayout.Split ? width : new(1, GridUnitType.Star);
            definition.MinWidth = Mode == DocumentLayout.Split ? Narrowest : 0;
            Children[column].Visibility = isShown ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
