using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.ToolTips;

/// <summary>
/// A tooltip at a piece of text.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="parameters">When it goes away.</param>
/// <param name="views">Draws what is in it.</param>
internal sealed class ToolTipPresenter(EditorView view, ToolTipParameters parameters, ElementViews views) : IToolTipPresenter
{
    private readonly ISpaceReservationManager _group = view.GetSpaceReservationManager(IntellisenseSpaceReservationManagerNames.QuickInfoSpaceReservationManagerName);
    private ISpaceReservationAgent? _agent;

    /// <inheritdoc/>
    public event EventHandler? Dismissed;

    /// <inheritdoc/>
    public void StartOrUpdate(ITrackingSpan applicableToSpan, IEnumerable<object> content)
    {
        Clear();
        var panel = new StackPanel();
        foreach (var element in content)
        {
            if (views.CreateViewElement<UIElement>(view, element) is { } drawn)
            {
                panel.Children.Add(drawn);
            }
        }

        if (panel.Children.Count == 0)
        {
            Dismiss();

            return;
        }

        var style = parameters.TrackMouse ? PopupStyles.DismissOnMouseLeaveTextOrContent : PopupStyles.None;
        _agent = _group.CreatePopupAgent(applicableToSpan, style, Frame(panel));
        _group.AgentChanged += OnAgentChanged;
        if (!parameters.IgnoreBufferChange)
        {
            view.TextBuffer.Changed += OnTextChanged;
        }

        _group.AddAgent(_agent);
    }

    /// <inheritdoc/>
    public void Dismiss()
    {
        Clear();
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    private static Border Frame(UIElement content)
    {
        var frame = new Border
        {
            BorderThickness = new Thickness(1),
            Child = content,
            CornerRadius = new CornerRadius(4),
            MaxWidth = 700,
            Padding = new Thickness(8, 5, 8, 6),
        };
        frame.SetResourceReference(Border.BackgroundProperty, EnvironmentColors.ToolTipBrushKey);
        frame.SetResourceReference(Border.BorderBrushProperty, EnvironmentColors.ToolTipBorderBrushKey);
        frame.SetResourceReference(TextBlock.ForegroundProperty, EnvironmentColors.ToolTipTextBrushKey);

        return frame;
    }

    private void Clear()
    {
        view.TextBuffer.Changed -= OnTextChanged;
        _group.AgentChanged -= OnAgentChanged;
        if (_agent is { } agent)
        {
            _agent = null;
            _group.RemoveAgent(agent);
        }
    }

    private void OnTextChanged(object? sender, TextContentChangedEventArgs e) => Dismiss();

    // The mouse has left, or the text has gone out of sight.
    private void OnAgentChanged(object? sender, SpaceReservationAgentChangedEventArgs e)
    {
        if (ReferenceEquals(e.OldAgent, _agent) && e.NewAgent is null)
        {
            if (parameters.KeepOpen && _agent is { } agent)
            {
                _group.AddAgent(agent);

                return;
            }

            _agent = null;
            Dismiss();
        }
    }
}
