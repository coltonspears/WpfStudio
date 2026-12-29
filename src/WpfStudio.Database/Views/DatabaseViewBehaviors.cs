using System.ComponentModel;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace WpfStudio.Database.Views;

/// <summary>Reusable, presentation-only adapters for WPF controls whose state is not bindable.</summary>
public static class DatabaseViewBehaviors
{
    public static readonly DependencyProperty LoadedCommandProperty = DependencyProperty.RegisterAttached("LoadedCommand", typeof(ICommand), typeof(DatabaseViewBehaviors), new PropertyMetadata(null, OnLoadedCommand));
    public static ICommand? GetLoadedCommand(DependencyObject value) => (ICommand?)value.GetValue(LoadedCommandProperty);
    public static void SetLoadedCommand(DependencyObject value, ICommand? command) => value.SetValue(LoadedCommandProperty, command);
    private static void OnLoadedCommand(DependencyObject value, DependencyPropertyChangedEventArgs args)
    {
        if (value is not FrameworkElement element) return;
        element.Loaded -= Loaded;
        element.IsVisibleChanged -= VisibilityChanged;
        if (args.NewValue is not null) { element.Loaded += Loaded; element.IsVisibleChanged += VisibilityChanged; }
    }
    private static void Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { IsVisible: true }) return;
        ICommand? command = GetLoadedCommand((DependencyObject)sender);
        if (command?.CanExecute(null) == true) command.Execute(null);
    }
    private static void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is true) Loaded(sender, new RoutedEventArgs());
    }

    /// <summary>From this width on there is room for the objects of the database beside the query.</summary>
    private const double Wide = 720;
    /// <summary>Under this height an editor and its results are both too low one above the other.</summary>
    private const double Low = 460;

    /// <summary>Has <see cref="IsWideProperty"/> and <see cref="IsBesideProperty"/> follow the size of the element.</summary>
    public static readonly DependencyProperty FollowsSizeProperty = DependencyProperty.RegisterAttached("FollowsSize", typeof(bool), typeof(DatabaseViewBehaviors), new PropertyMetadata(false, OnFollowsSize));
    public static bool GetFollowsSize(DependencyObject value) => (bool)value.GetValue(FollowsSizeProperty);
    public static void SetFollowsSize(DependencyObject value, bool follows) => value.SetValue(FollowsSizeProperty, follows);

    private static readonly DependencyPropertyKey IsWideKey = DependencyProperty.RegisterAttachedReadOnly("IsWide", typeof(bool), typeof(DatabaseViewBehaviors), new PropertyMetadata(false));
    public static readonly DependencyProperty IsWideProperty = IsWideKey.DependencyProperty;
    public static bool GetIsWide(DependencyObject value) => (bool)value.GetValue(IsWideProperty);

    private static readonly DependencyPropertyKey IsBesideKey = DependencyProperty.RegisterAttachedReadOnly("IsBeside", typeof(bool), typeof(DatabaseViewBehaviors), new PropertyMetadata(false));
    /// <summary>The element is wide and low, so what belongs together goes side by side.</summary>
    public static readonly DependencyProperty IsBesideProperty = IsBesideKey.DependencyProperty;
    public static bool GetIsBeside(DependencyObject value) => (bool)value.GetValue(IsBesideProperty);

    private static void OnFollowsSize(DependencyObject value, DependencyPropertyChangedEventArgs args)
    {
        if (value is not FrameworkElement element) return;
        element.SizeChanged -= FollowSize;
        if (args.NewValue is true) element.SizeChanged += FollowSize;
    }
    private static void FollowSize(object sender, SizeChangedEventArgs args)
    {
        var element = (FrameworkElement)sender;
        element.SetValue(IsWideKey, args.NewSize.Width >= Wide);
        element.SetValue(IsBesideKey, args.NewSize.Width >= Wide && args.NewSize.Height < Low);
    }

    /// <summary>Runs a command when a combo box's list opens, for lists that are read only when someone wants to choose from them.</summary>
    public static readonly DependencyProperty OpenedCommandProperty = DependencyProperty.RegisterAttached("OpenedCommand", typeof(ICommand), typeof(DatabaseViewBehaviors), new PropertyMetadata(null, OnOpenedCommand));
    public static ICommand? GetOpenedCommand(DependencyObject value) => (ICommand?)value.GetValue(OpenedCommandProperty);
    public static void SetOpenedCommand(DependencyObject value, ICommand? command) => value.SetValue(OpenedCommandProperty, command);
    private static void OnOpenedCommand(DependencyObject value, DependencyPropertyChangedEventArgs args)
    {
        if (value is not ComboBox box) return;
        box.DropDownOpened -= DropDownOpened;
        if (args.NewValue is not null) box.DropDownOpened += DropDownOpened;
    }
    private static void DropDownOpened(object? sender, EventArgs args)
    {
        if (sender is ComboBox box && GetOpenedCommand(box) is { } command && command.CanExecute(null)) command.Execute(null);
    }

    public static readonly DependencyProperty SelectedNodeProperty = DependencyProperty.RegisterAttached("SelectedNode", typeof(object), typeof(DatabaseViewBehaviors), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty TrackSelectionProperty = DependencyProperty.RegisterAttached("TrackSelection", typeof(bool), typeof(DatabaseViewBehaviors), new PropertyMetadata(false, OnSelectedNode));
    public static bool GetTrackSelection(DependencyObject value) => (bool)value.GetValue(TrackSelectionProperty);
    public static void SetTrackSelection(DependencyObject value, bool track) => value.SetValue(TrackSelectionProperty, track);
    public static object? GetSelectedNode(DependencyObject value) => value.GetValue(SelectedNodeProperty);
    public static void SetSelectedNode(DependencyObject value, object? node) => value.SetValue(SelectedNodeProperty, node);
    private static void OnSelectedNode(DependencyObject value, DependencyPropertyChangedEventArgs args)
    {
        if (value is not TreeView tree) return;
        tree.SelectedItemChanged -= SelectedChanged;
        if (args.NewValue is true) tree.SelectedItemChanged += SelectedChanged;
    }
    private static void SelectedChanged(object sender, RoutedPropertyChangedEventArgs<object> args) => ((TreeView)sender).SetCurrentValue(SelectedNodeProperty, args.NewValue);

    /// <summary>Builds a result grid's columns from its table. A column name is data, but the DataGrid's own generator parses it
    /// as a binding path: "Total.Count" shows empty cells, and "a]b" throws during layout before any event can intervene.</summary>
    public static readonly DependencyProperty ResultColumnsProperty = DependencyProperty.RegisterAttached("ResultColumns", typeof(DataTable), typeof(DatabaseViewBehaviors), new PropertyMetadata(null, OnResultColumns));
    public static DataTable? GetResultColumns(DependencyObject value) => (DataTable?)value.GetValue(ResultColumnsProperty);
    public static void SetResultColumns(DependencyObject value, DataTable? table) => value.SetValue(ResultColumnsProperty, table);
    private static void OnResultColumns(DependencyObject value, DependencyPropertyChangedEventArgs args)
    {
        if (value is not DataGrid grid) return;
        grid.Columns.Clear();
        if (args.NewValue is not DataTable table) return;
        var properties = ((ITypedList)table.DefaultView).GetItemProperties(null);
        foreach (DataColumn column in table.Columns)
            grid.Columns.Add(new DataGridTextColumn { Header = column.ColumnName, SortMemberPath = column.ColumnName, CanUserSort = CanSortBy(column.ColumnName), Binding = new Binding { Path = new PropertyPath("(0)", properties[column.ColumnName]), Mode = BindingMode.OneWay } });
    }
    /// <summary>A sort has to go by name: the collection view parses it as a binding path, and DataView.Sort splits it at commas.</summary>
    private static bool CanSortBy(string column)
    {
        if (column.Contains(',')) return false;
        try { _ = new PropertyPath(column); return true; }
        catch (InvalidOperationException) { return false; }
    }

    public static readonly DependencyProperty PasswordProperty = DependencyProperty.RegisterAttached("Password", typeof(string), typeof(DatabaseViewBehaviors), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPassword));
    public static string? GetPassword(DependencyObject value) => (string?)value.GetValue(PasswordProperty);
    public static void SetPassword(DependencyObject value, string? password) => value.SetValue(PasswordProperty, password);
    private static void OnPassword(DependencyObject value, DependencyPropertyChangedEventArgs args)
    {
        if (value is not PasswordBox box) return;
        box.PasswordChanged -= PasswordChanged;
        if (box.Password != (string?)args.NewValue) box.Password = (string?)args.NewValue ?? "";
        box.PasswordChanged += PasswordChanged;
    }
    private static void PasswordChanged(object sender, RoutedEventArgs args)
    {
        var box = (PasswordBox)sender;
        box.SetCurrentValue(PasswordProperty, box.Password);
    }
}
