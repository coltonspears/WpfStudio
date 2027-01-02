using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Views;

#pragma warning disable CS0618 // The older kind of hover information is what this is about.

namespace WpfStudio.Extensions.Host.Editing.Languages.Hover;

/// <summary>
/// WpfStudio's hover information, as older extensions know it. It shows by itself once the pointer rests, with what all extensions say.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="trigger">The place under the pointer.</param>
/// <param name="services">What a session takes.</param>
internal sealed class OlderHoverSession(EditorView view, ITrackingPoint trigger, SessionServices services) : GuestSession(view, trigger, services), IQuickInfoSession
{
    /// <inheritdoc/>
    public event EventHandler ApplicableToSpanChanged
    {
        add
        {
            // It never changes.
        }

        remove
        {
        }
    }

    /// <inheritdoc/>
    public BulkObservableCollection<object> QuickInfoContent { get; } = [];

    /// <inheritdoc/>
    public ITrackingSpan? ApplicableToSpan => null;

    /// <inheritdoc/>
    public bool TrackMouse => true;

    /// <inheritdoc/>
    public override void Start()
    {
    }

    /// <inheritdoc/>
    public override void Recalculate() => TellRecalculated();
}
