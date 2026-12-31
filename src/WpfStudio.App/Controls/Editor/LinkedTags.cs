using ICSharpCode.AvalonEdit.Document;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Keeps the two tags of a XAML element the same while the name of one is typed over, as one undoable step. The pair is found before
/// the first keystroke, when both names still agree, and followed until an edit leaves the name.
/// </summary>
internal sealed class LinkedTags
{
    private readonly EditorSurface _owner;
    private TextDocument? _document;
    private Name? _own, _partner;
    private int _changes;
    private bool _isApplying;

    public LinkedTags(EditorSurface owner)
    {
        _owner = owner;
        owner.TextArea.DocumentChanged += (_, _) => Follow(owner.Document);
        Follow(owner.Document);
    }

    /// <summary>A name that grows with what is typed at its edges, also from nothing.</summary>
    private sealed class Name
    {
        private readonly TextAnchor _start, _end;

        public Name(TextDocument document, TagName name)
        {
            _start = document.CreateAnchor(name.Start);
            _start.MovementType = AnchorMovementType.BeforeInsertion;
            _start.SurviveDeletion = true;
            _end = document.CreateAnchor(name.End);
            _end.MovementType = AnchorMovementType.AfterInsertion;
            _end.SurviveDeletion = true;
        }

        public int Start => _start.Offset;
        public int Length => _end.Offset - _start.Offset;
        public bool Holds(int offset, int length) => offset >= _start.Offset && offset + length <= _end.Offset;
    }

    private void Follow(TextDocument? document)
    {
        if (_document is { } previous)
        {
            previous.Changing -= DocumentChanging;
            previous.TextChanged -= DocumentTextChanged;
        }
        Forget();
        _changes = 0;
        _document = document;
        if (document is null) return;
        document.Changing += DocumentChanging;
        document.TextChanged += DocumentTextChanged;
    }

    private void Forget() => (_own, _partner) = (null, null);

    private void DocumentChanging(object? sender, DocumentChangeEventArgs e)
    {
        if (_isApplying) return;
        // Several changes at once come from a command, which sees to both tags itself.
        if (++_changes > 1 || !IsTypedInAName(e))
        {
            Forget();
            return;
        }
        if (_own?.Holds(e.Offset, e.RemovalLength) == true) return;
        Forget();
        if (!IsInTagName(_document!, e.Offset) || XamlTagPairs.At(_document!.Text, e.Offset) is not { } pair || e.Offset + e.RemovalLength > pair.Own.End) return;
        (_own, _partner) = (new(_document, pair.Own), new(_document, pair.Partner));
    }

    // Looked at first: the whole text is only put together for a name.
    private static bool IsInTagName(TextDocument document, int offset)
    {
        while (offset > 0 && XamlTagPairs.IsNamePart(document.GetCharAt(offset - 1))) offset--;
        return offset > 0 && document.GetCharAt(offset - 1) is '<' or '/';
    }

    private bool IsTypedInAName(DocumentChangeEventArgs e)
    {
        // The text of the file is being taken over.
        if (_owner.IsSyncing) return false;
        if (_owner.ViewModel is not { IsXaml: true, IsReadOnly: false } vm || vm.Preferences?.LinkXamlTags == false) return false;
        // Undo and redo bring the other tag along by themselves.
        if (!_document!.UndoStack.AcceptChanges) return false;
        // What is typed changes the text at the caret; what the designer or another program writes need not.
        var caret = _owner.CaretOffset;
        if (caret < e.Offset || caret > e.Offset + e.RemovalLength) return false;
        return e.InsertedText.Text.All(XamlTagPairs.IsNamePart);
    }

    // Raised before the undo step is closed, so what is written here is part of it.
    private void DocumentTextChanged(object? sender, EventArgs e)
    {
        if (_isApplying) return;
        _changes = 0;
        if (_own is not { } own || _partner is not { } partner) return;
        var name = _document!.GetText(own.Start, own.Length);
        if (name == _document.GetText(partner.Start, partner.Length)) return;
        _isApplying = true;
        try
        {
            _document.Replace(partner.Start, partner.Length, name);
        }
        finally
        {
            _isApplying = false;
        }
    }
}
