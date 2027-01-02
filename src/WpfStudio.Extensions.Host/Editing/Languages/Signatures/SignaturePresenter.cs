using System.Windows;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;

namespace WpfStudio.Extensions.Host.Editing.Languages.Signatures;

/// <summary>
/// Shows the parameters of a call in WpfStudio's look, above the call.
/// </summary>
internal sealed class SignaturePresenter : IPopupIntellisensePresenter, IIntellisenseCommandTarget
{
    private readonly ISignatureHelpSession _session;
    private readonly SignatureViewModel _model;

    /// <summary>
    /// Shows a call.
    /// </summary>
    /// <param name="session">The call.</param>
    public SignaturePresenter(ISignatureHelpSession session)
    {
        _session = session;
        _model = new SignatureViewModel(session);
        SurfaceElement = new SignatureView
        {
            DataContext = _model
        };
        session.SelectedSignatureChanged += (_, _) => PresentationSpanChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc/>
    public event EventHandler? PresentationSpanChanged;

    /// <inheritdoc/>
    public event EventHandler SurfaceElementChanged
    {
        add
        {
            // It stays the same.
        }

        remove
        {
        }
    }

    /// <inheritdoc/>
    public event EventHandler<ValueChangedEventArgs<PopupStyles>> PopupStylesChanged
    {
        add
        {
            // They stay the same.
        }

        remove
        {
        }
    }

    /// <inheritdoc/>
    public IIntellisenseSession Session => _session;

    /// <inheritdoc/>
    public UIElement SurfaceElement { get; }

    /// <inheritdoc/>
    public ITrackingSpan? PresentationSpan => _session.SelectedSignature?.ApplicableToSpan;

    /// <inheritdoc/>
    public PopupStyles PopupStyles => PopupStyles.PreferLeftOrTopPosition;

    /// <inheritdoc/>
    public string SpaceReservationManagerName => IntellisenseSpaceReservationManagerNames.SignatureHelpSpaceReservationManagerName;

    /// <inheritdoc/>
    public double Opacity
    {
        get => SurfaceElement.Opacity;
        set => SurfaceElement.Opacity = value;
    }

    /// <inheritdoc/>
    public bool ExecuteKeyboardCommand(IntellisenseKeyboardCommand command) => command switch
    {
        IntellisenseKeyboardCommand.Up   => _model.Move(-1),
        IntellisenseKeyboardCommand.Down => _model.Move(1),
        _                                => false
    };
}
