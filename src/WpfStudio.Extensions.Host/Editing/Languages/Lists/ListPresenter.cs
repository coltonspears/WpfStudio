using System.Windows;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lists;

/// <summary>
/// Shows a list of an extension in WpfStudio's look.
/// </summary>
internal sealed class ListPresenter : IPopupIntellisensePresenter, IIntellisenseCommandTarget
{
    private const int Page = 9;
    private readonly ICompletionSession _session;
    private readonly ListViewModel _model;

    /// <summary>
    /// Shows a list.
    /// </summary>
    /// <param name="session">The list.</param>
    public ListPresenter(ICompletionSession session)
    {
        _session = session;
        _model = new ListViewModel(session);
        SurfaceElement = new ListView
        {
            DataContext = _model
        };
        session.SelectedCompletionSetChanged += (_, _) => PresentationSpanChanged?.Invoke(this, EventArgs.Empty);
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
    public ITrackingSpan? PresentationSpan => _session.SelectedCompletionSet?.ApplicableTo;

    /// <inheritdoc/>
    public PopupStyles PopupStyles => PopupStyles.None;

    /// <inheritdoc/>
    public string SpaceReservationManagerName => IntellisenseSpaceReservationManagerNames.CompletionSpaceReservationManagerName;

    /// <inheritdoc/>
    public double Opacity
    {
        get => SurfaceElement.Opacity;
        set => SurfaceElement.Opacity = value;
    }

    /// <inheritdoc/>
    public bool ExecuteKeyboardCommand(IntellisenseKeyboardCommand command)
    {
        switch (command)
        {
            case IntellisenseKeyboardCommand.Up:
                return _model.Move(-1);
            case IntellisenseKeyboardCommand.Down:
                return _model.Move(1);
            case IntellisenseKeyboardCommand.PageUp:
                return _model.Move(-Page);
            case IntellisenseKeyboardCommand.PageDown:
                return _model.Move(Page);
            case IntellisenseKeyboardCommand.Enter:
                _session.Commit();

                return true;
            default:
                return false;
        }
    }
}
