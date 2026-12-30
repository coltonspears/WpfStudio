using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls.Editor.Documentation;

/// <summary>
/// Hides the documentation comments of a C# file while the setting is on. A comment opens in place from the mark behind its declaration,
/// from the keyboard, and whenever the caret is taken into it, as by a search; it stays open until it is put away again.
/// </summary>
internal sealed class EditorDocumentation
{
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(500);

    // Which comments were open, by where they start, for when a tab is shown again.
    private static readonly ConditionalWeakTable<DocumentState, HashSet<int>> OpenedComments = new();

    private readonly EditorSurface _owner;
    private readonly DispatcherTimer _timer;
    private DocumentationSections? _sections;
    private VisualLineElementGenerator[] _generators = [];

    /// <summary>
    /// Creates the part of <paramref name="owner"/> that hides comments. It does nothing until the setting is on.
    /// </summary>
    public EditorDocumentation(EditorSurface owner)
    {
        _owner = owner;
        _timer = new DispatcherTimer(TypingPause, DispatcherPriority.Background, (_, _) => Update(), owner.Dispatcher) { IsEnabled = false };
        owner.TextArea.Caret.PositionChanged += (_, _) => OnCaretMoved();
    }

    private bool IsWanted =>
        _owner.AttachedModel is { State.Extension: ".cs", Preferences.ShouldHideDocumentation: true };

    /// <summary>
    /// Hides the comments, or shows them again, as the setting says now.
    /// </summary>
    public void ApplyPreferences()
    {
        if (IsWanted)
        {
            Install();
        }
        else if (_owner.AttachedModel is { } model)
        {
            Uninstall(model.State);
        }
    }

    /// <summary>
    /// Shows every comment, and remembers which were open for the next time <paramref name="state"/> is shown.
    /// </summary>
    public void Uninstall(DocumentState state)
    {
        _timer.Stop();

        if (_sections is not { } sections)
        {
            return;
        }

        var opened = sections
            .All
            .Where(section => !section.IsHidden)
            .Select(section => section.Start)
            .ToHashSet();

        OpenedComments.AddOrUpdate(state, opened);
        sections.Lines.Clear();

        foreach (var generator in _generators)
        {
            _owner.TextArea.TextView.ElementGenerators.Remove(generator);
        }

        _sections = null;
        _generators = [];
    }

    /// <summary>
    /// Looks for the comments again once typing pauses.
    /// </summary>
    public void ScheduleUpdate()
    {
        if (_sections is null)
        {
            return;
        }

        _timer.Stop();
        _timer.Start();
    }

    /// <summary>
    /// The comment above the declaration on <paramref name="line"/>, if it can be hidden.
    /// </summary>
    public DocumentationSection? AboveLine(DocumentLine line) => _sections?.AboveLine(line);

    /// <summary>
    /// Opens a hidden comment with the caret at its words, or hides an open one.
    /// </summary>
    public void Toggle(DocumentationSection section)
    {
        if (section.IsHidden)
        {
            Open(section);
        }
        else
        {
            Hide(section);
        }
    }

    /// <summary>
    /// Opens or hides the comment the caret is in or whose declaration it is at. False when there is none.
    /// </summary>
    public bool ToggleAtCaret()
    {
        Update();
        var caret = _owner.CaretOffset;
        var section = _sections?.All.FirstOrDefault(section => caret > section.Start && caret <= section.Declaration.EndOffset);

        if (section is null)
        {
            return false;
        }

        Toggle(section);

        return true;
    }

    /// <summary>
    /// Opens the hidden comment that a deletion would reach into, in place of the deletion: it would take the whole comment unseen.
    /// </summary>
    public bool OpenBeforeDeleting(ICommand command)
    {
        if (_sections is not { } sections)
        {
            return false;
        }

        return _owner.TextArea.Selection.IsEmpty
            ? OpenAtCaret(sections, command)
            : ShowInSelection(sections, command);
    }

    /// <summary>
    /// Opens the hidden comment <paramref name="line"/> belongs to, before lines are moved past it. False when it belongs to none.
    /// </summary>
    public bool OpenBeforeMoving(DocumentLine line)
    {
        if (_sections?.HiddenAt(line.EndOffset) is not { } section)
        {
            return false;
        }

        _sections.Show(section);

        return true;
    }

    private bool OpenAtCaret(DocumentationSections sections, ICommand command)
    {
        if (DeletionReach.Of(command, _owner.Document, _owner.CaretOffset) is not { } reach)
        {
            return false;
        }

        var touched = sections.All.FirstOrDefault(section => section.IsHidden && (reach == section.Start || reach == section.End));

        if (touched is null)
        {
            return false;
        }

        Open(touched);

        return true;
    }

    // The selection stays, so that the same key deletes it now that the comment in it is seen.
    private bool ShowInSelection(DocumentationSections sections, ICommand command)
    {
        if (!DeletionReach.IncludesSelection(command))
        {
            return false;
        }

        var hidden = sections.HiddenIn(_owner.TextArea.Selection);

        foreach (var section in hidden)
        {
            sections.Show(section);
        }

        return hidden.Count > 0;
    }

    private void Install()
    {
        if (_sections is not null)
        {
            return;
        }

        var sections = new DocumentationSections(_owner);
        _sections = sections;

        // The editor's own generator only ties the lines to the text view; the one before it draws. Both come after the mark, which can
        // stand where a comment begins.
        _generators =
        [
            new DocumentationMarkGenerator(_owner, this),
            new HiddenDocumentationGenerator(sections.Lines),
            new FoldingElementGenerator { FoldingManager = sections.Lines },
        ];

        foreach (var generator in _generators)
        {
            _owner.TextArea.TextView.ElementGenerators.Add(generator);
        }

        sections.Update();

        if (_owner.AttachedModel is not { } model || !OpenedComments.TryGetValue(model.State, out var opened))
        {
            return;
        }

        foreach (var section in sections.All.Where(section => opened.Contains(section.Start)))
        {
            sections.Show(section);
        }
    }

    private void Update()
    {
        _timer.Stop();
        _sections?.Update();
    }

    private void Open(DocumentationSection section)
    {
        _sections?.Show(section);
        var comment = new DocumentationComment(_owner.Document.GetLineByOffset(section.Start).NextLine.Offset, section.End);

        _owner.TextArea.ClearSelection();
        _owner.CaretOffset = DocumentationComments.WordsOf(_owner.Text, comment);
        _owner.TextArea.Caret.BringCaretToView();
        _owner.TextArea.Focus();
    }

    private void Hide(DocumentationSection section)
    {
        if (_owner.CaretOffset > section.Start && _owner.CaretOffset <= section.End)
        {
            _owner.TextArea.ClearSelection();
            _owner.CaretOffset = TextUtilities.GetLeadingWhitespace(_owner.Document, section.Declaration).EndOffset;
        }

        _sections?.Hide(section);
    }

    private void OnCaretMoved()
    {
        if (_sections is not { } sections)
        {
            return;
        }

        var caret = _owner.CaretOffset;

        if (sections.HiddenAt(caret) is not { } section)
        {
            StayBeforeTheMark();
        }
        else if (caret == section.End && !IsSelectionInside(section))
        {
            // The End key and a click behind the line lead here; the line ends where the comment begins.
            _owner.CaretOffset = section.Start;
        }
        else
        {
            sections.Show(section);
        }
    }

    private bool IsSelectionInside(DocumentationSection section) =>
        _owner.SelectionLength > 0 && _owner.SelectionStart > section.Start;

    // The End key leads behind the mark, though what is typed there goes in front of it.
    private void StayBeforeTheMark()
    {
        var caret = _owner.TextArea.Caret;
        var line = _owner.Document.GetLineByOffset(caret.Offset);

        if (caret.Offset != line.EndOffset
            || AboveLine(line) is null
            || _owner.TextArea.TextView.GetVisualLine(line.LineNumber) is not { } visualLine)
        {
            return;
        }

        var column = visualLine.GetVisualColumn(caret.Offset - visualLine.FirstDocumentLine.Offset);

        if (caret.VisualColumn > column)
        {
            caret.VisualColumn = column;
        }
    }
}
