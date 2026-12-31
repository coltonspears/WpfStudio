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
    // One at a time: two of them do not fit.
    private Enlarged? _enlarged;

    /// <param name="Part">What stands beside the documents: the group itself, or the groups it is one of.</param>
    /// <param name="Groups">The groups in it, which all have the room.</param>
    private sealed record Enlarged(Side Part, IReadOnlyList<LayoutAnchorablePane> Groups, GridLength Before, double Given);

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
        var part = Beside(group);
        var isEnlarged = _enlarged is { } enlarged && (enlarged.Groups.Contains(group) || ReferenceEquals(enlarged.Part.Element, part?.Element));
        if (part is null && !isEnlarged) return false;
        // Another one goes back first: its size can be part of this one's.
        GiveBack();
        if (isEnlarged) return true;
        var size = available();
        var given = part!.IsHeight ? size.Height - LeftForDocuments : size.Width * SideShare;
        var now = part.Get();
        if (now.IsAbsolute && now.Value >= given) return false;
        // The height a pane borrowed is not the group's own, and is lent again afterwards.
        var before = part.IsHeight && ReferenceEquals(part.Element, group) ? heights.OwnHeight(group) : now;
        LayoutAnchorablePane[] groups = part.Element is LayoutAnchorablePane ? [group] : [.. ((ILayoutElement)part.Element).Descendents().OfType<LayoutAnchorablePane>()];
        Enlarge(new(part, groups, before, given));
        return true;
    }

    /// <summary>Does something, such as saving the layout, with every group at its own size.</summary>
    public void AtOwnSize(Action action)
    {
        if (_enlarged is not { } enlarged)
        {
            action();
            return;
        }
        ForgetAll();
        enlarged.Part.Set(enlarged.Before);
        try
        {
            action();
        }
        finally
        {
            Enlarge(enlarged);
        }
    }

    /// <summary>The layout was replaced by another, or the user has given the part a size.</summary>
    public void ForgetAll()
    {
        if (_enlarged is not { } enlarged) return;
        _enlarged = null;
        enlarged.Part.Element.PropertyChanged -= PartChanged;
        foreach (var group in enlarged.Groups) group.SetValue(IsEnlargedKey, false);
    }

    private void Enlarge(Enlarged enlarged)
    {
        enlarged.Part.Set(new GridLength(enlarged.Given));
        _enlarged = enlarged;
        enlarged.Part.Element.PropertyChanged += PartChanged;
        foreach (var group in enlarged.Groups) group.SetValue(IsEnlargedKey, true);
    }

    private void GiveBack()
    {
        if (_enlarged is not { } enlarged) return;
        ForgetAll();
        enlarged.Part.Set(enlarged.Before);
        if (enlarged.Part is { IsHeight: true, Element: LayoutAnchorablePane group }) heights.Give(group, group.SelectedContent?.ContentId);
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

    // A size the user drags the group to is the one it has from then on.
    private void PartChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(LayoutPanel.DockHeight) or nameof(LayoutPanel.DockWidth)) || _enlarged is not { } enlarged) return;
        var now = enlarged.Part.Get();
        if (!now.IsAbsolute || Math.Abs(now.Value - enlarged.Given) > 1) ForgetAll();
    }
}
