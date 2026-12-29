using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.CodeCompletion;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// The card beside a completion list that says what the selected entry is. It opens once the selection rests: a window of its own
/// takes 20 to 40 ms to build, and the list selects an entry with the first letter of every word that is typed. While it is open it
/// follows the selection the same way.
/// </summary>
internal sealed class CompletionDetails
{
    internal static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(150);
    private readonly CompletionList _list;
    private readonly DispatcherTimer _timer;
    private readonly ToolTip _card;
    private CompletionRow? _shown;

    public CompletionDetails(CompletionWindow window)
    {
        _list = window.CompletionList;
        _card = new ToolTip { PlacementTarget = window, Placement = PlacementMode.Right };
        _timer = new(Rest, DispatcherPriority.Background, (_, _) => Show(), window.Dispatcher) { IsEnabled = false };
        _list.SelectionChanged += SelectionChanged;
        window.Closing += Closing;
    }

    public bool IsOpen => _card.IsOpen;

    private void SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        _timer.Stop();
        if (!ReferenceEquals(_list.SelectedItem, _shown)) _timer.Start();
    }

    private void Show()
    {
        _timer.Stop();
        _shown = _list.SelectedItem as CompletionRow;
        if (_shown?.Details is { } details)
        {
            _card.Content = details as UIElement ?? new TextBlock { Text = details.ToString(), TextWrapping = TextWrapping.Wrap };
            _card.IsOpen = true;
        }
        else
        {
            _card.IsOpen = false;
        }
    }

    private void Closing(object? sender, CancelEventArgs args)
    {
        _timer.Stop();
        _list.SelectionChanged -= SelectionChanged;
        _card.IsOpen = false;
        _card.Content = null;
    }
}
