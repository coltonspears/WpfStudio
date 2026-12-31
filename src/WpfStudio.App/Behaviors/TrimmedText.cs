using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfStudio.App.Behaviors;

/// <summary>Text too long for its place ends in an ellipsis, and the pointer over it shows all of it.</summary>
[StyleTypedProperty(Property = "ColumnStyle", StyleTargetType = typeof(TextBlock))]
public static class TrimmedText
{
    /// <summary>A text block shows its whole text in a tooltip, but only while it is trimmed.</summary>
    public static readonly DependencyProperty HasToolTipProperty = DependencyProperty.RegisterAttached("HasToolTip", typeof(bool), typeof(TrimmedText), new PropertyMetadata(false, HasToolTipChanged));
    public static bool GetHasToolTip(DependencyObject target) => (bool)target.GetValue(HasToolTipProperty);
    public static void SetHasToolTip(DependencyObject target, bool value) => target.SetValue(HasToolTipProperty, value);

    private static void HasToolTipChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not TextBlock block) return;
        block.MouseEnter -= ShowWhenTrimmed;
        if ((bool)args.NewValue) block.MouseEnter += ShowWhenTrimmed;
    }

    private static void ShowWhenTrimmed(object sender, MouseEventArgs args)
    {
        var block = (TextBlock)sender;
        block.ToolTip = IsTrimmed(block) ? block.Text : null;
    }

    private static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached("Shown", typeof(bool), typeof(TrimmedText), new PropertyMetadata(false));
    private static bool _everywhere;

    /// <summary>
    /// Gives every text of the application that is trimmed the same tooltip, without marking each one. A text that has a tooltip, or is
    /// in something that has one, keeps it.
    /// </summary>
    public static void ShowEverywhere()
    {
        if (_everywhere) return;
        _everywhere = true;
        EventManager.RegisterClassHandler(typeof(TextBlock), UIElement.MouseEnterEvent, new MouseEventHandler(ShowUnlessDescribed));
    }

    private static void ShowUnlessDescribed(object sender, MouseEventArgs args)
    {
        var block = (TextBlock)sender;
        if (block.TextTrimming == TextTrimming.None || GetHasToolTip(block)) return;
        bool shown = (bool)block.GetValue(ShownProperty);
        if (!shown && IsDescribed(block)) return;
        // The text or the room for it may have changed since the last time.
        if (IsTrimmed(block))
        {
            block.ToolTip = block.Text;
            block.SetValue(ShownProperty, true);
        }
        else if (shown)
        {
            block.ClearValue(FrameworkElement.ToolTipProperty);
            block.ClearValue(ShownProperty);
        }
    }

    private static bool IsDescribed(TextBlock block)
    {
        // A tooltip that is bound and empty for now is one all the same.
        if (block.ReadLocalValue(FrameworkElement.ToolTipProperty) != DependencyProperty.UnsetValue) return true;
        for (DependencyObject? element = block; element is not null; element = VisualTreeHelper.GetParent(element))
            if (element is FrameworkElement { ToolTip: not null }) return true;
        return false;
    }

    internal static bool IsTrimmed(TextBlock block)
    {
        if (string.IsNullOrEmpty(block.Text)) return false;
        var text = new FormattedText(block.Text, CultureInfo.CurrentCulture, block.FlowDirection, new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch),
            block.FontSize, Brushes.Black, null, TextOptions.GetTextFormattingMode(block), VisualTreeHelper.GetDpi(block).PixelsPerDip);
        return text.WidthIncludingTrailingWhitespace + block.Padding.Left + block.Padding.Right > block.ActualWidth + 0.5;
    }

    /// <summary>
    /// The style for the text columns of a grid that have none of their own. A text column takes no implicit style, so without this
    /// every one of them cuts long text off mid-letter unless it is told not to.
    /// </summary>
    public static readonly DependencyProperty ColumnStyleProperty = DependencyProperty.RegisterAttached("ColumnStyle", typeof(Style), typeof(TrimmedText), new PropertyMetadata(null, ColumnStyleChanged));
    public static Style? GetColumnStyle(DependencyObject target) => (Style?)target.GetValue(ColumnStyleProperty);
    public static void SetColumnStyle(DependencyObject target, Style? value) => target.SetValue(ColumnStyleProperty, value);

    private static void ColumnStyleChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not DataGrid grid || args.NewValue is not Style style) return;
        foreach (var column in grid.Columns) Apply(column, style);
        // The grid owns its columns, so this handler lives as long as the grid.
        if (args.OldValue is null) grid.Columns.CollectionChanged += ColumnsChanged;

        void ColumnsChanged(object? sender, NotifyCollectionChangedEventArgs change)
        {
            if (GetColumnStyle(grid) is not { } current) return;
            foreach (var column in change.NewItems?.OfType<DataGridColumn>() ?? []) Apply(column, current);
        }
    }

    private static void Apply(DataGridColumn column, Style style)
    {
        if (column is DataGridTextColumn text && DependencyPropertyHelper.GetValueSource(text, DataGridBoundColumn.ElementStyleProperty).BaseValueSource == BaseValueSource.Default)
            text.ElementStyle = style;
    }
}
