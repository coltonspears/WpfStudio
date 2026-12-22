using ICSharpCode.AvalonEdit.Editing;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls;

/// <summary>
/// Extend and shrink selection: from the caret to the name it is on, the expression, the statement, the block and on to
/// the whole file, and back down the same way.
/// </summary>
public sealed partial class EditorSurface
{
    // The selections from the one extending began at to the whole text, and which of them is selected now. They hold as long
    // as the text and the selection are what the last step left, so only the first step asks what surrounds the caret.
    private List<TextRange> _selectionSteps = [];
    private int _selectionStep, _selectionCaret;
    private long _selectionVersion = -1;
    private bool _findingSteps;
    private int _waitingSteps;

    private void ResizeSelection(bool extend)
    {
        if (ViewModel is { } vm) ResizeSelectionAsync(extend).Forget(vm.ReportFault);
    }

    /// <summary>Selects the next larger piece around the selection, or returns to the one before it.</summary>
    internal async Task ResizeSelectionAsync(bool extend)
    {
        if (ViewModel is not { } vm || !ReferenceEquals(vm, _attached) || TextArea.Selection is RectangleSelection) return;
        // Keys pressed while the first answer is on its way are steps to take once it is here.
        if (_findingSteps)
        {
            _waitingSteps += extend ? 1 : -1;
            return;
        }
        if (!IsAtStep(vm))
        {
            if (!extend) return; // There is nothing to go back to.
            int start = SelectionLength > 0 ? SelectionStart : CaretOffset, length = SelectionLength, caret = CaretOffset;
            long version = vm.State.Version;
            IReadOnlyList<TextRange> syntax;
            _findingSteps = true;
            _waitingSteps = 0;
            try
            {
                syntax = await vm.SelectionRangesAsync(start, length);
            }
            finally
            {
                _findingSteps = false;
            }
            if (!ReferenceEquals(vm, _attached) || version != vm.State.Version || caret != CaretOffset || length != SelectionLength) return;
            var text = Text;
            _selectionSteps = [new(start, length)];
            while (SelectionRanges.Next(text, _selectionSteps[^1].Start, _selectionSteps[^1].Length, syntax) is { } next) _selectionSteps.Add(next);
            _selectionStep = 0;
            _selectionCaret = caret;
            _selectionVersion = version;
            SelectStep(1 + _waitingSteps);
            return;
        }
        SelectStep(_selectionStep + (extend ? 1 : -1));
    }

    private bool IsAtStep(EditorViewModel vm) => _selectionVersion == vm.State.Version && _selectionStep < _selectionSteps.Count
        && _selectionSteps[_selectionStep] is var step && step.Length == SelectionLength && (step.Length == 0 ? step.Start == CaretOffset : step.Start == SelectionStart);

    private void SelectStep(int step)
    {
        step = Math.Clamp(step, 0, _selectionSteps.Count - 1);
        if (step == _selectionStep) return;
        _selectionStep = step;
        var (start, length) = (_selectionSteps[step].Start, _selectionSteps[step].Length);
        // The view stays where it is: what is being selected is around what one was looking at.
        if (length == 0)
        {
            TextArea.ClearSelection();
            CaretOffset = _selectionCaret;
        }
        else Select(start, length);
        TextArea.Focus();
    }
}
