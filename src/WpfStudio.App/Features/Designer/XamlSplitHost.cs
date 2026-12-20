using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using WpfStudio.App.Controls;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.Features.Designer;

/// <summary>
/// Lays out a XAML tab's markup and, when the tab is split, its preview with a splitter between them. The markup element
/// is added once and only moved between cells, so the editor keeps its caret, selection, undo and scroll position when
/// the split opens, closes, turns or swaps. The preview view is built when the split opens and dropped when it closes.
/// </summary>
[ContentProperty(nameof(Markup))]
public sealed class XamlSplitHost : Grid
{
    public static readonly DependencyProperty SplitProperty = DependencyProperty.Register(
        nameof(Split),
        typeof(XamlSplitViewModel),
        typeof(XamlSplitHost),
        new PropertyMetadata(
            null,
            (owner, args) => ((XamlSplitHost)owner).SplitChanged(
                (XamlSplitViewModel?)args.OldValue,
                (XamlSplitViewModel?)args.NewValue)));

    private const double BarSize = 30;
    private const double MinimumSide = 140;
    private const double SplitterSize = 1;

    private XamlSplitPreview? _preview;
    private GridSplitter? _splitter;
    private Border? _markupBar;
    private Border? _previewBar;
    private bool _attached;

    public XamlSplitHost()
    {
        Loaded += (_, _) =>
        {
            Attach();
            Arrange();
        };
        Unloaded += (_, _) => Detach();
    }

    public XamlSplitViewModel? Split
    {
        get => (XamlSplitViewModel?)GetValue(SplitProperty);
        set => SetValue(SplitProperty, value);
    }

    /// <summary>The editor and what sits beside it, such as the marker bar.</summary>
    public UIElement? Markup
    {
        get => field;
        set
        {
            if (ReferenceEquals(field, value))
            {
                return;
            }

            if (field is not null)
            {
                Children.Remove(field);
            }

            field = value;
            if (value is not null)
            {
                Children.Insert(0, value);
            }

            Arrange();
        }
    }

    private void SplitChanged(XamlSplitViewModel? previous, XamlSplitViewModel? next)
    {
        if (_attached && previous is not null)
        {
            previous.PropertyChanged -= SplitPropertyChanged;
        }

        if (_attached && next is not null)
        {
            next.PropertyChanged += SplitPropertyChanged;
        }

        if (_preview is not null)
        {
            _preview.DataContext = next;
        }

        Arrange();
    }

    // Subscribed only while loaded, so a tab the docking layout dropped does not stay reachable from its view model.
    private void Attach()
    {
        if (_attached)
        {
            return;
        }

        _attached = true;
        if (Split is { } split)
        {
            split.PropertyChanged += SplitPropertyChanged;
        }
    }

    private void Detach()
    {
        if (!_attached)
        {
            return;
        }

        _attached = false;
        if (Split is { } split)
        {
            split.PropertyChanged -= SplitPropertyChanged;
        }
    }

    private void SplitPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(XamlSplitViewModel.ShowsSplit) or nameof(XamlSplitViewModel.Layout))
        {
            Arrange();
        }
    }

    private void Arrange()
    {
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        if (Split is not { ShowsSplit: true } split)
        {
            RemovePreview();
            if (Markup is not null)
            {
                Place(Markup, 0, false);
                Markup.Visibility = Visibility.Visible;
            }

            return;
        }

        var layout = split.Layout;
        bool stacked = layout.Orientation == SplitOrientation.Stacked;
        var preview = EnsurePreview(split);
        var splitter = _splitter ??= CreateSplitter();
        var markupBar = _markupBar ??= CreateBar("Markup", "Show the XAML", nameof(XamlSplitViewModel.ShowBothCommand));
        var previewBar = _previewBar ??= CreateBar("Artboard", "Show the preview", nameof(XamlSplitViewModel.ShowBothCommand));
        foreach (var part in new UIElement[] { splitter, markupBar, previewBar })
        {
            if (!Children.Contains(part))
            {
                Children.Add(part);
            }
        }

        bool markupFolded = layout.Collapsed == SplitSide.Markup;
        bool previewFolded = layout.Collapsed == SplitSide.Preview;
        GridLength markupLength = markupFolded
            ? new(BarSize)
            : previewFolded
                ? new(1, GridUnitType.Star)
                : new(layout.Ratio, GridUnitType.Star);
        GridLength previewLength = previewFolded
            ? new(BarSize)
            : markupFolded
                ? new(1, GridUnitType.Star)
                : new(1 - layout.Ratio, GridUnitType.Star);
        int markupIndex = layout.PreviewFirst ? 2 : 0;
        int previewIndex = 2 - markupIndex;
        var lengths = new GridLength[3];
        lengths[markupIndex] = markupLength;
        lengths[previewIndex] = previewLength;
        lengths[1] = new(SplitterSize);
        for (int index = 0; index < 3; index++)
        {
            bool side = index != 1;
            bool folded = index == markupIndex ? markupFolded : previewFolded;
            double minimum = side && !folded && layout.Collapsed == SplitSide.None ? MinimumSide : 0;
            if (stacked)
            {
                RowDefinitions.Add(new RowDefinition
                {
                    Height = lengths[index],
                    MinHeight = minimum,
                });
            }
            else
            {
                ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = lengths[index],
                    MinWidth = minimum,
                });
            }
        }

        if (Markup is not null)
        {
            Place(Markup, markupIndex, stacked);
            Markup.Visibility = markupFolded ? Visibility.Collapsed : Visibility.Visible;
        }

        Place(preview, previewIndex, stacked);
        preview.Visibility = previewFolded ? Visibility.Collapsed : Visibility.Visible;
        Place(markupBar, markupIndex, stacked);
        markupBar.Visibility = markupFolded ? Visibility.Visible : Visibility.Collapsed;
        Place(previewBar, previewIndex, stacked);
        previewBar.Visibility = previewFolded ? Visibility.Visible : Visibility.Collapsed;
        Place(splitter, 1, stacked);
        splitter.Visibility = layout.Collapsed == SplitSide.None ? Visibility.Visible : Visibility.Collapsed;
        splitter.ResizeDirection = stacked ? GridResizeDirection.Rows : GridResizeDirection.Columns;
        splitter.Margin = stacked ? new Thickness(0, -3, 0, -3) : new Thickness(-3, 0, -3, 0);
        splitter.BorderThickness = stacked ? new Thickness(0, 3, 0, 3) : new Thickness(3, 0, 3, 0);
        splitter.Tag = (markupIndex, previewIndex, stacked);
    }

    private static void Place(UIElement element, int index, bool stacked)
    {
        SetRow(element, stacked ? index : 0);
        SetColumn(element, stacked ? 0 : index);
    }

    private XamlSplitPreview EnsurePreview(XamlSplitViewModel split)
    {
        if (_preview is null)
        {
            _preview = new XamlSplitPreview
            {
                DataContext = split,
            };
            Children.Add(_preview);
        }

        return _preview;
    }

    private void RemovePreview()
    {
        foreach (var part in new UIElement?[] { _preview, _splitter, _markupBar, _previewBar })
        {
            if (part is not null)
            {
                Children.Remove(part);
            }
        }

        _preview = null;
    }

    private GridSplitter CreateSplitter()
    {
        var splitter = new GridSplitter
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            BorderBrush = System.Windows.Media.Brushes.Transparent,
            Focusable = false,
        };
        splitter.SetResourceReference(BackgroundProperty, "BorderBrush");
        SetZIndex(splitter, 1);
        AutomationProperties.SetName(splitter, "Split between the XAML and the preview");
        splitter.DragCompleted += SplitterDragCompleted;
        return splitter;
    }

    private void SplitterDragCompleted(object sender, DragCompletedEventArgs args)
    {
        if (Split is not { } split || _splitter?.Tag is not ValueTuple<int, int, bool> tracks)
        {
            return;
        }

        var (markupIndex, previewIndex, stacked) = tracks;
        // The last drag step may not be laid out yet; the sizes read below must be the ones the user let go at.
        UpdateLayout();
        double Size(int index) => stacked
            ? RowDefinitions.Count > index ? RowDefinitions[index].ActualHeight : 0
            : ColumnDefinitions.Count > index ? ColumnDefinitions[index].ActualWidth : 0;
        split.SetRatio(split.Layout.RatioFromSizes(Size(markupIndex), Size(previewIndex)));
    }

    private Border CreateBar(string icon, string toolTip, string command)
    {
        var button = new Button
        {
            ToolTip = toolTip,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(1),
        };
        button.SetResourceReference(StyleProperty, "IconButton");
        Ui.SetIcon(button, icon);
        AutomationProperties.SetName(button, toolTip);
        button.SetBinding(
            System.Windows.Controls.Primitives.ButtonBase.CommandProperty,
            new System.Windows.Data.Binding(nameof(Split) + "." + command)
            {
                Source = this,
            });
        var bar = new Border
        {
            Child = button,
            BorderThickness = new Thickness(0),
            Visibility = Visibility.Collapsed,
        };
        bar.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        return bar;
    }
}
