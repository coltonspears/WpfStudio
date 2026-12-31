using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace WpfStudio.App.Controls;

/// <summary>
/// The highlight that sweeps along a thin bar while something is at work. It moves only while it is in view: an animation that runs
/// on in a hidden bar has the whole window drawn anew sixty times a second, for as long as the window is open.
/// </summary>
public sealed class ActivitySweep : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = Shape.FillProperty.AddOwner(typeof(ActivitySweep), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    // Of the bar's length.
    private const double HighlightLength = 0.3;
    private static readonly Duration SweepTime = TimeSpan.FromSeconds(1.4);
    private static readonly Brush Fade = CreateFade();
    private readonly TranslateTransform _place = new();

    public ActivitySweep()
    {
        ClipToBounds = true;
        IsVisibleChanged += (_, _) => Update();
        SizeChanged += (_, _) => Update();
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>Whether the highlight is moving.</summary>
    internal bool IsMoving => _place.HasAnimatedProperties;

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Fill is not { } fill || ActualWidth <= 0) return;
        var highlight = new Rect(0, 0, ActualWidth * HighlightLength, ActualHeight);
        drawingContext.PushTransform(_place);
        drawingContext.PushOpacityMask(Fade);
        drawingContext.DrawRectangle(fill, null, highlight);
        drawingContext.Pop();
        drawingContext.Pop();
    }

    private void Update()
    {
        if (!IsVisible || ActualWidth <= 0)
        {
            _place.BeginAnimation(TranslateTransform.XProperty, null);
            return;
        }
        _place.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-ActualWidth * HighlightLength, ActualWidth, SweepTime)
        {
            RepeatBehavior = RepeatBehavior.Forever
        });
    }

    private static LinearGradientBrush CreateFade()
    {
        var fade = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(Colors.Transparent, 0),
                new GradientStop(Colors.Black, 0.5),
                new GradientStop(Colors.Transparent, 1)
            }
        };
        fade.Freeze();
        return fade;
    }
}
