using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AvalonDock.Layout;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Gives a group of tool panes most of the window for as long as it is wanted, and the size it had when it is not: a history, a
/// profile or a long list next to the code needs a look at its full height now and then. The documents keep a strip of their own.
/// </summary>
/// <param name="available">The size of the docking area.</param>
internal sealed class PaneRoom(Func<Size> available, LentHeights heights)
{
    private const double LeftForDocuments = 130;
    private const double SideShare = 0.62;
    private readonly Dictionary<LayoutAnchorablePane, Enlarged> _enlarged = [];

    /// <param name="Part">What stands beside the documents: the group itself, or the groups it is one of.</param>
    private sealed record Enlarged(Side Part, GridLength Before, double Given);

    /// <summary>The height or width of a part of the layout. AvalonDock keeps to itself what its parts have in common.</summary>
    private sealed record Side(LayoutElement Element, bool IsHeight, Func<GridLength> Get, Action<GridLength> Set)
    {
        public static Side? Of(ILayoutElement part, bool isHeight) => part switch
        {
            LayoutAnchorablePane pane => Of(pane, isHeight),
            LayoutAnchorablePaneGroup groups => Of(groups, isHeight),
            LayoutPanel panel => Of(panel, isHeight),
            _ => null
        };

        private static Side Of<T>(LayoutPositionableGroup<T> part, bool isHeight) where T : class, ILayoutElement => isHeight
            ? new(part, true, () => part.DockHeight, length => part.DockHeight = length)
            : new(part, false, () => part.DockWidth, length => part.DockWidth = length);
    }

    private static readonly DependencyPropertyKey IsEnlargedKey = DependencyProperty.RegisterAttachedReadOnly("IsEnlarged", typeof(bool), typeof(PaneRoom), new PropertyMetadata(false));
    public static readonly DependencyProperty IsEnlargedProperty = IsEnlargedKey.DependencyProperty;

    /// <summary>Whether a group of tool panes has been given most of the window.</summary>
    public static bool GetIsEnlarged(DependencyObject group) => (bool)group.GetValue(IsEnlargedProperty);

    public static readonly DependencyProperty TogglesProperty = DependencyProperty.RegisterAttached("Toggles", typeof(LayoutContent), typeof(PaneRoom), new PropertyMetadata(null, TogglesChanged));

    /// <summary>The pane whose group a button enlarges and makes small again.</summary>
    public static LayoutContent? GetToggles(DependencyObject button) => (LayoutContent?)button.GetValue(TogglesProperty);
    public static void SetToggles(DependencyObject button, LayoutContent? value) => button.SetValue(TogglesProperty, value);

    private static void TogglesChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not ButtonBase button) return;
        button.Click -= Clicked;
        if (args.NewValue is not null) button.Click += Clicked;
    }

    private static void Clicked(object sender, RoutedEventArgs args)
    {
        if (GetToggles((DependencyObject)sender) is { Root.Manager: { } manager } pane) DockingBehavior.ToggleRoom(manager, pane);
    }

    /// <summary>Enlarges the group a pane is in, or gives it its size back. False when there is nothing beside it to take room from.</summary>
    public bool Toggle(LayoutContent pane)
    {
        if (pane.Parent is not LayoutAnchorablePane group) return false;
        if (_enlarged.TryGetValue(group, out var enlarged))
        {
            Forget(group);
            enlarged.Part.Set(enlarged.Before);
            if (enlarged.Part.IsHeight && ReferenceEquals(enlarged.Part.Element, group)) heights.Give(group, pane.ContentId);
            return true;
        }
        if (Beside(group) is not { } part) return false;
        var size = available();
        var given = part.IsHeight ? size.Height - LeftForDocuments : size.Width * SideShare;
        var now = part.Get();
        if (now.IsAbsolute && now.Value >= given) return false;
        // The height a pane borrowed is not the group's own, and is lent again afterwards.
        var before = part.IsHeight && ReferenceEquals(part.Element, group) ? heights.OwnHeight(group) : now;
        enlarged = new(part, before, given);
        // One at a time: two of them do not fit.
        foreach (var other in _enlarged.ToArray())
        {
            Forget(other.Key);
            other.Value.Part.Set(other.Value.Before);
        }
        part.Set(new GridLength(given));
        _enlarged[group] = enlarged;
        group.SetValue(IsEnlargedKey, true);
        part.Element.PropertyChanged += PartChanged;
        return true;
    }

    /// <summary>Does something, such as saving the layout, with every group at its own size.</summary>
    public void AtOwnSize(Action action)
    {
        var enlarged = _enlarged.ToArray();
        foreach (var (group, _) in enlarged) Forget(group);
        foreach (var (_, one) in enlarged) one.Part.Set(one.Before);
        try
        {
            action();
        }
        finally
        {
            foreach (var (group, one) in enlarged)
            {
                one.Part.Set(new GridLength(one.Given));
                _enlarged[group] = one;
                group.SetValue(IsEnlargedKey, true);
                one.Part.Element.PropertyChanged += PartChanged;
            }
        }
    }

    /// <summary>The layout was replaced by another.</summary>
    public void ForgetAll()
    {
        foreach (var group in _enlarged.Keys.ToArray()) Forget(group);
    }

    /// <summary>The part of the layout that shares a row or column with the documents and holds the group.</summary>
    private static Side? Beside(LayoutAnchorablePane group)
    {
        for (ILayoutElement part = group; part.Parent is { } parent; part = parent)
        {
            if (!parent.Descendents().OfType<LayoutDocumentPane>().Any()) continue;
            return parent is LayoutPanel panel ? Side.Of(part, panel.Orientation == Orientation.Vertical) : null;
        }
        return null;
    }

    private void Forget(LayoutAnchorablePane group)
    {
        if (!_enlarged.Remove(group, out var enlarged)) return;
        enlarged.Part.Element.PropertyChanged -= PartChanged;
        group.SetValue(IsEnlargedKey, false);
    }

    // A size the user drags the group to is the one it has from then on.
    private void PartChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(LayoutPanel.DockHeight) or nameof(LayoutPanel.DockWidth))) return;
        foreach (var (group, enlarged) in _enlarged.ToArray())
        {
            var now = enlarged.Part.Get();
            if (ReferenceEquals(sender, enlarged.Part.Element) && (!now.IsAbsolute || Math.Abs(now.Value - enlarged.Given) > 1)) Forget(group);
        }
    }
}
