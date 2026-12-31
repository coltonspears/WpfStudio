using System.Windows;
using System.Windows.Media;

namespace WpfStudio.PreviewHost;

/// <summary>
/// Where visuals are in the viewport, for one pass over a view that does not change meanwhile. Each visual's place is worked out from
/// its parent's. Asking WPF for the whole way up each time makes it measure everything inside every ancestor that has an effect again,
/// which for a large view under a shadow took longer than laying the view out.
/// </summary>
internal sealed class ViewportTransforms(Visual viewport)
{
    private enum Reach
    {
        /// <summary>The visual is not inside the viewport, such as a popup's content or an element that was never shown.</summary>
        Outside,
        /// <summary>The matrix leads from the visual to the viewport.</summary>
        Matrix,
        /// <summary>Something on the way is not a matrix, such as a 3D scene, so WPF is asked for the whole way.</summary>
        Whole
    }

    private readonly Dictionary<Visual, (Reach Reach, Matrix Matrix)> _known = new(ReferenceEqualityComparer.Instance)
    {
        [viewport] = (Reach.Matrix, Matrix.Identity)
    };

    /// <summary>The visual's own rectangle in the viewport, or null when it is not in there.</summary>
    public Rect? Bounds(Visual visual)
    {
        var (reach, matrix) = Find(visual);
        if (reach == Reach.Outside) return null;
        try
        {
            var rectangle = visual is UIElement element ? new Rect(element.RenderSize) : VisualTreeHelper.GetDescendantBounds(visual);
            return reach == Reach.Matrix ? Rect.Transform(rectangle, matrix) : visual.TransformToAncestor(viewport).TransformBounds(rectangle);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private (Reach Reach, Matrix Matrix) Find(Visual visual)
    {
        // Up to the first visual whose place is known, then back down.
        var path = new Stack<Visual>();
        (Reach Reach, Matrix Matrix) found;
        for (var current = visual; !_known.TryGetValue(current, out found);)
        {
            path.Push(current);
            var parent = VisualTreeHelper.GetParent(current);
            if (parent is Visual next)
            {
                current = next;
                continue;
            }
            // A parent that is not a Visual is an element of a 3D scene.
            found = (parent is null ? Reach.Outside : Reach.Whole, Matrix.Identity);
            break;
        }
        while (path.Count > 0)
        {
            var current = path.Pop();
            if (found.Reach == Reach.Matrix) found = Step(current, found.Matrix);
            _known[current] = found;
        }
        return found;
    }

    private static (Reach Reach, Matrix Matrix) Step(Visual visual, Matrix parent) =>
        VisualTreeHelper.GetParent(visual) is Visual owner && visual.TransformToAncestor(owner) is Transform transform
            ? (Reach.Matrix, transform.Value * parent)
            : (Reach.Whole, Matrix.Identity);
}
