using System.Windows;
using System.Windows.Controls;

namespace WpfStudio.Runtime.Debugging;

/// <summary>
/// Lays out a row of a list of values, name, value and type, in the same columns whatever the row's indentation. The columns are
/// shares of the list's width, which all rows and the header inherit from the list.
/// </summary>
public sealed class ValueRowPanel : Panel
{
    /// <summary>How much further to the right a tree starts the rows of each level.</summary>
    private const double Indentation = 14;
    private const double Narrowest = 36;

    public static readonly DependencyProperty NameShareProperty = DependencyProperty.RegisterAttached("NameShare", typeof(double), typeof(ValueRowPanel),
        new FrameworkPropertyMetadata(0.3, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty TypeShareProperty = DependencyProperty.RegisterAttached("TypeShare", typeof(double), typeof(ValueRowPanel),
        new FrameworkPropertyMetadata(0.25, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty DepthProperty = DependencyProperty.Register(nameof(Depth), typeof(int), typeof(ValueRowPanel),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static double GetNameShare(DependencyObject element) => (double)element.GetValue(NameShareProperty);
    public static void SetNameShare(DependencyObject element, double value) => element.SetValue(NameShareProperty, value);
    public static double GetTypeShare(DependencyObject element) => (double)element.GetValue(TypeShareProperty);
    public static void SetTypeShare(DependencyObject element, double value) => element.SetValue(TypeShareProperty, value);

    /// <summary>How many rows the row is inside of.</summary>
    public int Depth
    {
        get => (int)GetValue(DepthProperty);
        set => SetValue(DepthProperty, value);
    }

    /// <summary>The widths of the three columns in a row of the given width.</summary>
    internal static (double Name, double Value, double Type) Columns(double width, int depth, double nameShare, double typeShare)
    {
        double indent = depth * Indentation, whole = width + indent;
        double name = Math.Clamp(whole * nameShare - indent, Math.Min(Narrowest, width), Math.Max(width - 2 * Narrowest, Math.Min(Narrowest, width)));
        double type = Math.Clamp(whole * typeShare, 0, Math.Max(0, width - name - Narrowest));
        return (name, Math.Max(0, width - name - type), type);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width, height = 0;
        foreach (var (child, column) in Cells(width))
        {
            child.Measure(new Size(column, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double left = 0;
        foreach (var (child, column) in Cells(finalSize.Width))
        {
            child.Arrange(new Rect(left, 0, column, finalSize.Height));
            left += column;
        }
        return finalSize;
    }

    private IEnumerable<(UIElement Child, double Width)> Cells(double width)
    {
        var (name, value, type) = Columns(width, Depth, GetNameShare(this), GetTypeShare(this));
        double[] columns = [name, value, type];
        return InternalChildren.Cast<UIElement>().Zip(columns);
    }
}
