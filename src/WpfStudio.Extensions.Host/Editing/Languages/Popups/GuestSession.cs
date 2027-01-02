using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Popups;

/// <summary>
/// Something that an extension opens over the text, from when it opens until it closes.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="trigger">The place that it is about.</param>
/// <param name="services">What it takes.</param>
internal abstract class GuestSession(EditorView view, ITrackingPoint trigger, SessionServices services) : IIntellisenseSession
{
    private SessionPopup? _popup;

    /// <inheritdoc/>
    public event EventHandler? PresenterChanged;

    /// <inheritdoc/>
    public event EventHandler? Dismissed;

    /// <inheritdoc/>
    public event EventHandler? Recalculated;

    /// <inheritdoc/>
    public PropertyCollection Properties { get; } = new();

    /// <inheritdoc/>
    public ITextView TextView => view;

    /// <inheritdoc/>
    public IIntellisensePresenter? Presenter { get; private set; }

    /// <inheritdoc/>
    public bool IsDismissed { get; private set; }

    /// <summary>
    /// The editor.
    /// </summary>
    protected EditorView View => view;

    /// <summary>
    /// What it takes.
    /// </summary>
    protected SessionServices Services => services;

    /// <inheritdoc/>
    public ITrackingPoint? GetTriggerPoint(ITextBuffer textBuffer) => ReferenceEquals(textBuffer, trigger.TextBuffer) ? trigger : null;

    /// <inheritdoc/>
    public SnapshotPoint? GetTriggerPoint(ITextSnapshot textSnapshot) => ReferenceEquals(textSnapshot.TextBuffer, trigger.TextBuffer) ? trigger.GetPoint(textSnapshot) : null;

    /// <inheritdoc/>
    public abstract void Start();

    /// <inheritdoc/>
    public abstract void Recalculate();

    /// <inheritdoc/>
    public virtual bool Match() => false;

    /// <inheritdoc/>
    public void Collapse() => Dismiss();

    /// <inheritdoc/>
    public virtual void Dismiss()
    {
        if (IsDismissed)
        {
            return;
        }

        IsDismissed = true;
        _popup?.Dispose();
        _popup = null;
        SessionStacks.Remove(services.Stacks.GetStackForTextView(view), this);
        services.Guard.RaiseEvent(this, Dismissed);
    }

    /// <summary>
    /// Brings it on the screen, in the way of an extension if there is one that wants to show it.
    /// </summary>
    /// <param name="present">Shows it in WpfStudio's way.</param>
    protected void Show(Func<IIntellisensePresenter> present)
    {
        Presenter = Orderer.Order(services.Languages.Presenters)
            .Where(provider => provider.Metadata.Fits(view))
            .Select(provider => services.Guard.InstantiateExtension(this, provider) is { } maker
                ? services.Guard.CallExtensionPoint(maker, () => maker.TryCreateIntellisensePresenter(this), null)
                : null)
            .FirstOrDefault(presenter => presenter is not null) ?? present();
        services.Stacks.GetStackForTextView(view).PushSession(this);
        if (Presenter is IPopupIntellisensePresenter popup)
        {
            _popup = new SessionPopup(view, popup, Dismiss);
        }

        services.Guard.RaiseEvent(this, PresenterChanged);
    }

    /// <summary>
    /// Tells extensions that its content is new.
    /// </summary>
    protected void TellRecalculated() => services.Guard.RaiseEvent(this, Recalculated);
}
