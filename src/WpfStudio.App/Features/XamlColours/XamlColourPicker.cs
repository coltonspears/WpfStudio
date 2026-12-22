using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using WpfStudio.App.Controls;
using WpfStudio.Core.Text.XamlColours;

namespace WpfStudio.App.Features.XamlColours;

/// <summary>
/// The colour picker card: a saturation and value square, hue and alpha bars, the hex text and the bytes, the project's colours and
/// the choice of a resource with the same colour. Enter accepts and Escape cancels; the editor applies or drops the change.
/// </summary>
internal sealed class XamlColourPicker : Border
{
    private readonly XamlColourPlane _plane;
    private readonly XamlColourBar _hue, _alpha;
    private readonly Border _before = new() { Width = 28, Height = 22 }, _after = new() { Width = 28, Height = 22 };
    private readonly WrapPanel _projectColours = new() { MaxWidth = 236 };
    private readonly TextBlock _projectCaption;

    public XamlColourPicker(XamlColourPickerModel model)
    {
        Model = model;
        DataContext = model;
        Padding = new Thickness(10);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6);
        Margin = new Thickness(0, 2, 8, 8);
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.28, Direction = 270 };
        SetResourceReference(BackgroundProperty, "RaisedBrush");
        SetResourceReference(BorderBrushProperty, "StrongBorderBrush");
        TextElement.SetFontSize(this, 12);
        SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);

        _plane = new XamlColourPlane(model) { Width = 180, Height = 140, ToolTip = "Saturation and brightness" };
        _hue = new XamlColourBar(model, isAlpha: false) { Width = 16, Height = 140, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Hue" };
        _alpha = new XamlColourBar(model, isAlpha: true) { Width = 16, Height = 140, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Opacity (alpha)" };
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(_plane);
        top.Children.Add(_hue);
        top.Children.Add(_alpha);

        _before.Background = XamlColourBrushes.Checked(model.Original.Colour);
        _before.ToolTip = "Before: " + model.Original.Colour.Describe();
        var preview = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        preview.Children.Add(_before);
        preview.Children.Add(_after);
        var hex = new TextBox { Width = 132, Margin = new Thickness(8, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "#RGB, #ARGB, #RRGGBB, #AARRGGBB, sc# or a colour name" };
        Label(hex, "Hex colour");
        hex.SetBinding(TextBox.TextProperty, new Binding(nameof(XamlColourPickerModel.Hex)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        var hexRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        hexRow.Children.Add(preview);
        hexRow.Children.Add(hex);
        var invalid = new TextBlock { Text = "Not a colour; the colour is unchanged", Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        invalid.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");

        var bytes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (label, path, name) in new[] { ("R", nameof(XamlColourPickerModel.Red), "Red"), ("G", nameof(XamlColourPickerModel.Green), "Green"), ("B", nameof(XamlColourPickerModel.Blue), "Blue"), ("A", nameof(XamlColourPickerModel.Alpha), "Alpha") })
        {
            bytes.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(bytes.Children.Count == 0 ? 0 : 6, 0, 3, 0) });
            var box = new NumberBox { Minimum = 0, Maximum = 255, Width = 44 };
            Label(box, name);
            box.SetBinding(NumberBox.ValueProperty, new Binding(path) { Mode = BindingMode.TwoWay });
            bytes.Children.Add(box);
        }

        _projectCaption = new TextBlock { Text = "Colours in this project", Margin = new Thickness(0, 10, 0, 4), Visibility = Visibility.Collapsed };
        _projectCaption.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var useResource = new CheckBox { Content = "Use resource", VerticalAlignment = VerticalAlignment.Center, ToolTip = "Write a reference to the resource with this colour instead of the colour itself" };
        useResource.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(XamlColourPickerModel.UseResource)) { Mode = BindingMode.TwoWay });
        var keys = new ComboBox { Width = 140, Margin = new Thickness(8, 0, 0, 0) };
        Label(keys, "Resource");
        keys.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(XamlColourPickerModel.MatchingKeys)) { Mode = BindingMode.OneWay });
        keys.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(XamlColourPickerModel.SelectedKey)) { Mode = BindingMode.TwoWay });
        var resourceRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        resourceRow.Children.Add(useResource);
        resourceRow.Children.Add(keys);

        var hint = new TextBlock { Text = "Enter or click away to apply · Esc to cancel", Margin = new Thickness(0, 10, 0, 0), FontSize = 11 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");

        var card = new StackPanel();
        foreach (var part in new UIElement[] { top, hexRow, invalid, bytes, _projectCaption, _projectColours, resourceRow, hint }) card.Children.Add(part);
        Child = card;

        void Refresh()
        {
            _after.Background = XamlColourBrushes.Checked(model.Colour);
            _after.ToolTip = "After: " + model.Colour.Describe();
            invalid.Visibility = model.HexIsValid ? Visibility.Collapsed : Visibility.Visible;
            resourceRow.Visibility = model.CanUseResource ? Visibility.Visible : Visibility.Collapsed;
            _plane.InvalidateVisual();
            _hue.InvalidateVisual();
            _alpha.InvalidateVisual();
        }
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(XamlColourPickerModel.ProjectColours)) ShowProjectColours();
            else Refresh();
        };
        Refresh();
        ShowProjectColours();
        Loaded += (_, _) =>
        {
            hex.Focus();
            hex.SelectAll();
        };
        // After the number boxes and the hex box have taken what was typed, so Enter accepts what is shown.
        AddHandler(KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Accepted?.Invoke();
            }
        }), handledEventsToo: true);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Cancelled?.Invoke();
            }
        };
    }

    public XamlColourPickerModel Model { get; }
    /// <summary>Enter was pressed: apply the colour.</summary>
    public event Action? Accepted;
    /// <summary>Escape was pressed: leave the text as it was.</summary>
    public event Action? Cancelled;

    private static void Label(DependencyObject element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    private void ShowProjectColours()
    {
        _projectColours.Children.Clear();
        foreach (var use in Model.ProjectColours)
        {
            var chip = new Border { Width = 18, Height = 18, Margin = new Thickness(0, 0, 4, 4), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2), Cursor = Cursors.Hand, Background = XamlColourBrushes.Checked(use.Colour) };
            chip.SetResourceReference(BorderBrushProperty, "StrongBorderBrush");
            chip.ToolTip = use.Colour.Describe() + (use.Keys.Count > 0 ? " · " + string.Join(", ", use.Keys.Take(6)) + (use.Keys.Count > 6 ? ", …" : "") : "")
                + (use.Uses == 1 ? " · used once" : $" · used {use.Uses} times");
            var colour = use.Colour;
            chip.MouseLeftButtonDown += (_, e) => e.Handled = true;
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                Model.SetColour(colour);
            };
            _projectColours.Children.Add(chip);
        }
        _projectCaption.Visibility = _projectColours.Visibility = Model.ProjectColours.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>Frozen brushes for colours, with a checkerboard under colours that are not opaque so their transparency shows.</summary>
internal static class XamlColourBrushes
{
    private static readonly Brush Checker = CreateChecker();

    public static Color ToColor(XamlColour colour) => Color.FromArgb(colour.A, colour.R, colour.G, colour.B);

    public static Brush Solid(XamlColour colour)
    {
        var brush = new SolidColorBrush(ToColor(colour));
        brush.Freeze();
        return brush;
    }

    /// <summary>The colour over a checkerboard when it is not opaque.</summary>
    public static Brush Checked(XamlColour colour)
    {
        if (colour.IsOpaque) return Solid(colour);
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Checker, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        group.Children.Add(new GeometryDrawing(Solid(colour), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        brush.Freeze();
        return brush;
    }

    private static Brush CreateChecker()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        var dark = new GeometryGroup();
        dark.Children.Add(new RectangleGeometry(new Rect(0, 0, 4, 4)));
        dark.Children.Add(new RectangleGeometry(new Rect(4, 4, 4, 4)));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)), null, dark));
        var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        brush.Freeze();
        return brush;
    }
}

/// <summary>The square of saturation (left to right) and value (bottom to top) at the model's hue. Drag to choose.</summary>
internal sealed class XamlColourPlane(XamlColourPickerModel model) : FrameworkElement
{
    private static readonly Brush Whiten = Frozen(new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0));
    private static readonly Brush Darken = Frozen(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90));
    private static readonly Pen Outer = (Pen)Frozen(new Pen(Brushes.Black, 2.5)), Inner = (Pen)Frozen(new Pen(Brushes.White, 1.5));

    internal static Freezable Frozen(Freezable value)
    {
        value.Freeze();
        return value;
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext context)
    {
        var bounds = new Rect(RenderSize);
        context.DrawRectangle(XamlColourBrushes.Solid(new XamlColourHsv(model.Hue, 1, 1).ToColour()), null, bounds);
        context.DrawRectangle(Whiten, null, bounds);
        context.DrawRectangle(Darken, null, bounds);
        var point = new Point(model.Saturation * bounds.Width, (1 - model.Value) * bounds.Height);
        context.DrawEllipse(null, Outer, point, 5, 5);
        context.DrawEllipse(null, Inner, point, 5, 5);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        CaptureMouse();
        Pick(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) Pick(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        ReleaseMouseCapture();
    }

    private void Pick(MouseEventArgs e)
    {
        var point = e.GetPosition(this);
        if (ActualWidth > 0 && ActualHeight > 0) model.SetSaturationValue(point.X / ActualWidth, 1 - point.Y / ActualHeight);
    }
}

/// <summary>A vertical bar for the hue (top 0°, bottom 360°) or the alpha (top opaque, bottom transparent). Drag to choose.</summary>
internal sealed class XamlColourBar(XamlColourPickerModel model, bool isAlpha) : FrameworkElement
{
    private static readonly Brush HueBrush = CreateHue();
    private static readonly Pen Outer = (Pen)XamlColourPlane.Frozen(new Pen(Brushes.Black, 1)), Inner = (Pen)XamlColourPlane.Frozen(new Pen(Brushes.White, 1));

    protected override void OnRender(DrawingContext context)
    {
        var bounds = new Rect(RenderSize);
        if (isAlpha)
        {
            context.DrawRectangle(XamlColourBrushes.Checked(new XamlColour(0, 0, 0, 0)), null, bounds);
            var colour = XamlColourBrushes.ToColor(model.Colour);
            var fade = new LinearGradientBrush(Color.FromArgb(255, colour.R, colour.G, colour.B), Color.FromArgb(0, colour.R, colour.G, colour.B), 90);
            fade.Freeze();
            context.DrawRectangle(fade, null, bounds);
        }
        else context.DrawRectangle(HueBrush, null, bounds);
        double y = (isAlpha ? 1 - model.Colour.A / 255.0 : model.Hue / 360) * bounds.Height;
        context.DrawRectangle(null, Outer, new Rect(-0.5, y - 2.5, bounds.Width + 1, 5));
        context.DrawRectangle(null, Inner, new Rect(0.5, y - 1.5, Math.Max(0, bounds.Width - 1), 3));
    }

    private static Brush CreateHue()
    {
        var stops = new GradientStopCollection();
        for (int step = 0; step <= 6; step++) stops.Add(new GradientStop(XamlColourBrushes.ToColor(new XamlColourHsv(step * 60 % 360, 1, 1).ToColour()), step / 6.0));
        var brush = new LinearGradientBrush(stops, 90);
        brush.Freeze();
        return brush;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        CaptureMouse();
        Pick(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) Pick(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        ReleaseMouseCapture();
    }

    private void Pick(MouseEventArgs e)
    {
        if (ActualHeight <= 0) return;
        double share = Math.Clamp(e.GetPosition(this).Y / ActualHeight, 0, 1);
        if (isAlpha) model.SetAlpha((byte)Math.Round((1 - share) * 255)); else model.SetHue(share * 360);
    }
}
