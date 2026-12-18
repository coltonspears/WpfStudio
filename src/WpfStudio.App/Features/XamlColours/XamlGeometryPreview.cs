using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfStudio.Core.Text.XamlColours;

namespace WpfStudio.App.Features.XamlColours;

/// <summary>Path markup read by WPF: the frozen shape, or why WPF could not read it.</summary>
internal sealed record XamlGeometryShape(Geometry? Geometry, string? Error);

/// <summary>
/// The hover card's preview of path markup: the shape WPF draws for it, fitted to 120 × 120 in the theme's text colour, with its size.
/// The markup is found and parsed off the UI thread with WPF's own <see cref="Geometry.Parse"/>; the shape is frozen so the UI can draw it.
/// </summary>
internal static class XamlGeometryPreview
{
    private const double Side = 120;

    /// <summary>The shape for the markup at <paramref name="offset"/>; null when there is no path markup there.</summary>
    public static Task<XamlGeometryShape?> ReadAsync(string text, int offset, CancellationToken token) => Task.Run(() =>
    {
        if (XamlGeometryText.At(text, offset, token) is not { } span) return null;
        token.ThrowIfCancellationRequested();
        try
        {
            var geometry = Geometry.Parse(span.Text);
            geometry.Freeze();
            return new XamlGeometryShape(geometry, null);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or InvalidOperationException or OverflowException)
        {
            return new XamlGeometryShape(null, exception.Message);
        }
    }, token);

    /// <summary>A new element for the card each time: the card is rebuilt as slower parts of the hover arrive.</summary>
    public static UIElement Build(XamlGeometryShape shape)
    {
        var panel = new StackPanel();
        if (shape.Geometry is not { } geometry)
        {
            var error = new TextBlock { Text = "Not valid path markup: " + shape.Error, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
            error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            panel.Children.Add(error);
            return panel;
        }
        var bounds = geometry.Bounds;
        if (bounds.IsEmpty)
        {
            panel.Children.Add(Muted("Empty geometry"));
            return panel;
        }
        // Scaled so its larger side fills the square, and centred; a line with no width or height still shows.
        double scale = (Side - 8) / Math.Max(Math.Max(bounds.Width, bounds.Height), 1e-9);
        var transform = new TransformGroup();
        transform.Children.Add(new TranslateTransform(-bounds.X, -bounds.Y));
        transform.Children.Add(new ScaleTransform(scale, scale));
        transform.Children.Add(new TranslateTransform((Side - bounds.Width * scale) / 2, (Side - bounds.Height * scale) / 2));
        var fitted = new GeometryGroup { Transform = transform };
        fitted.Children.Add(geometry);
        fitted.Freeze();
        var path = new System.Windows.Shapes.Path { Data = fitted, Width = Side, Height = Side, StrokeThickness = 1 };
        path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextBrush");
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextBrush");
        var frame = new Border { Width = Side + 2, Height = Side + 2, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Child = path };
        frame.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        panel.Children.Add(frame);
        panel.Children.Add(Muted(string.Create(CultureInfo.InvariantCulture, $"{bounds.Width:0.##} × {bounds.Height:0.##}")));
        return panel;
    }

    private static TextBlock Muted(string text)
    {
        var block = new TextBlock { Text = text, Margin = new Thickness(0, 4, 0, 0) };
        block.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        return block;
    }
}
