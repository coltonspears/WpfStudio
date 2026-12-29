using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfStudio.App.Controls;

/// <summary>
/// One row of a toolbar that makes room instead of cutting its text off. While everything fits it is an ordinary row. When it
/// does not, the children with a <see cref="GivesWayProperty"/> step aside in that order, 1 first: a button with an icon keeps
/// the icon and drops its label (see <see cref="Ui.CompactProperty"/>), and a child marked <see cref="HidesProperty"/> leaves.
/// The children marked <see cref="FillsProperty"/> then take the width that is left, one after the other.
/// </summary>
public sealed class ToolbarRow : Panel
{
    /// <summary>When this child steps aside: 1 before 2, and so on. 0, the default, never does.</summary>
    public static readonly DependencyProperty GivesWayProperty = DependencyProperty.RegisterAttached("GivesWay", typeof(int), typeof(ToolbarRow),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static int GetGivesWay(DependencyObject target) => (int)target.GetValue(GivesWayProperty);
    public static void SetGivesWay(DependencyObject target, int value) => target.SetValue(GivesWayProperty, value);

    /// <summary>
    /// Stepping aside means leaving the row. For captions and the like: a command that is hidden cannot be found. A child that fills
    /// as well is shown whole or not at all, its place staying empty: the first letters of a number of projects say nothing.
    /// </summary>
    public static readonly DependencyProperty HidesProperty = DependencyProperty.RegisterAttached("Hides", typeof(bool), typeof(ToolbarRow),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static bool GetHides(DependencyObject target) => (bool)target.GetValue(HidesProperty);
    public static void SetHides(DependencyObject target, bool value) => target.SetValue(HidesProperty, value);

    /// <summary>
    /// The child takes the width the others leave: up to its MaxWidth, or up to its content's when it is aligned left, and never less
    /// than its MinWidth. An empty one pushes what follows it to the right.
    /// </summary>
    public static readonly DependencyProperty FillsProperty = DependencyProperty.RegisterAttached("Fills", typeof(bool), typeof(ToolbarRow),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static bool GetFills(DependencyObject target) => (bool)target.GetValue(FillsProperty);
    public static void SetFills(DependencyObject target, bool value) => target.SetValue(FillsProperty, value);

    // Children that left the row in the last measure.
    private readonly HashSet<UIElement> _hidden = [];
    // The width the content of each child that fills would like, in the last measure, where that matters.
    private readonly Dictionary<UIElement, double> _wanted = [];

    protected override Size MeasureOverride(Size available)
    {
        var children = InternalChildren.OfType<UIElement>().ToArray();
        var fixedWidth = children.Where(child => !GetFills(child)).ToArray();
        var unbounded = new Size(double.PositiveInfinity, available.Height);
        _hidden.Clear();
        foreach (var child in children) SetCompact(child, false);
        foreach (var child in fixedWidth) child.Measure(unbounded);

        var least = children.Where(GetFills).Sum(Least);
        foreach (var stage in children.Select(GetGivesWay).Where(order => order > 0).Distinct().Order())
        {
            if (Taken(fixedWidth) + least <= available.Width) break;
            foreach (var child in children.Where(child => GetGivesWay(child) == stage))
            {
                if (GetHides(child))
                {
                    _hidden.Add(child);
                    continue;
                }
                SetCompact(child, true);
                if (!GetFills(child)) child.Measure(unbounded);
            }
        }

        _wanted.Clear();
        foreach (var child in children.OfType<FrameworkElement>().Where(child => GetFills(child) && (GetHides(child) || child.HorizontalAlignment == HorizontalAlignment.Left)))
        {
            child.Measure(unbounded);
            _wanted[child] = child.DesiredSize.Width;
        }
        foreach (var (child, width) in Shares(children, available.Width - Taken(fixedWidth)))
        {
            // One that gets what it would like keeps that measure. The width is rounded to whole pixels, and a text measured again with a
            // fraction of one too little would lose its last letters to an ellipsis.
            if (!_wanted.TryGetValue(child, out var wanted) || width < wanted) child.Measure(new Size(width, available.Height));
        }
        var shown = children.Where(child => !_hidden.Contains(child)).ToArray();
        return new Size(Math.Min(available.Width, shown.Sum(child => child.DesiredSize.Width)), shown.Length == 0 ? 0 : shown.Max(child => child.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var children = InternalChildren.OfType<UIElement>().ToArray();
        var shares = Shares(children, final.Width - Taken(children.Where(child => !GetFills(child)))).ToDictionary(share => share.Child, share => share.Width);
        double left = 0;
        foreach (var child in children)
        {
            if (_hidden.Contains(child))
            {
                // Out of sight rather than collapsed: the child's own Visibility may be bound.
                child.Arrange(new Rect(new Point(-20_000, 0), child.DesiredSize));
                continue;
            }
            var width = shares.GetValueOrDefault(child, child.DesiredSize.Width);
            var whole = !GetFills(child) || !GetHides(child) || _wanted.GetValueOrDefault(child) <= width + 0.5;
            child.Arrange(new Rect(whole ? left : -20_000, 0, width, final.Height));
            left += width;
        }
        return final;
    }

    private double Taken(IEnumerable<UIElement> children) => children.Where(child => !_hidden.Contains(child)).Sum(child => child.DesiredSize.Width);

    /// <summary>The width of each child that fills. The earlier ones choose first, but leave the later ones their MinWidth.</summary>
    private IReadOnlyList<(UIElement Child, double Width)> Shares(IEnumerable<UIElement> children, double rest)
    {
        var shares = new List<(UIElement, double)>();
        var filling = children.Where(child => GetFills(child) && child.Visibility != Visibility.Collapsed && !_hidden.Contains(child)).ToArray();
        var later = filling.Sum(Least);
        foreach (var child in filling)
        {
            later -= Least(child);
            var width = Math.Max(Least(child), Math.Min(Most(child), rest - later));
            shares.Add((child, width));
            rest -= width;
        }
        return shares;
    }

    private static double Least(UIElement child) => child is FrameworkElement { Visibility: not Visibility.Collapsed } element ? element.MinWidth + element.Margin.Left + element.Margin.Right : 0;
    private double Most(UIElement child)
    {
        var limit = child is FrameworkElement element ? element.MaxWidth + element.Margin.Left + element.Margin.Right : double.PositiveInfinity;
        return child is FrameworkElement { HorizontalAlignment: HorizontalAlignment.Left } ? Math.Min(limit, _wanted.GetValueOrDefault(child, double.PositiveInfinity)) : limit;
    }

    private static void SetCompact(UIElement child, bool compact)
    {
        if (Ui.GetCompact(child) == compact) return;
        Ui.SetCompact(child, compact);
        // A label that goes makes only its own parent measure again, so a measure asked for from up here would stop at the
        // elements in between, which still count as measured.
        Invalidate(child);

        static void Invalidate(DependencyObject element)
        {
            (element as UIElement)?.InvalidateMeasure();
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++) Invalidate(VisualTreeHelper.GetChild(element, index));
        }
    }
}
