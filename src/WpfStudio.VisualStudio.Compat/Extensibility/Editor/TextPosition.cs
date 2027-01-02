namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// A place in a text.
/// </summary>
public readonly struct TextPosition : IComparable<TextPosition>
{
    public TextPosition(ITextDocumentSnapshot document, int offset)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, document.Length);
        Document = document;
        Offset = offset;
    }

    public ITextDocumentSnapshot Document { get; }

    public int Offset { get; }

    public static implicit operator int(TextPosition position) => position.Offset;

    public static TextPosition operator +(TextPosition position, int offset) => position.Add(offset);

    public static TextPosition operator -(TextPosition position, int offset) => position.Subtract(offset);

    public static int operator -(TextPosition left, TextPosition right) => left.Difference(right);

    public static bool operator ==(TextPosition left, TextPosition right) => left.Document == right.Document && left.Offset == right.Offset;

    public static bool operator !=(TextPosition left, TextPosition right) => !(left == right);

    public static bool operator <(TextPosition left, TextPosition right) => left.CompareTo(right) < 0;

    public static bool operator >(TextPosition left, TextPosition right) => left.CompareTo(right) > 0;

    public static bool operator <=(TextPosition left, TextPosition right) => left.CompareTo(right) <= 0;

    public static bool operator >=(TextPosition left, TextPosition right) => left.CompareTo(right) >= 0;

    public TextPosition Add(int offset) => new(Document, Offset + offset);

    public TextPosition Subtract(int offset) => new(Document, Offset - offset);

    public int Difference(TextPosition other) => Offset - other.Offset;

    public char GetChar() => Document[Offset];

    public ITextDocumentSnapshotLine GetContainingLine() => Document.GetLineFromPosition(Offset);

    public TextPosition TranslateTo(ITextDocumentSnapshot targetDocumentVersion, TextPositionTrackingMode trackingMode) => targetDocumentVersion.TranslatePositionTo(this, trackingMode);

    public int CompareTo(TextPosition other) => Offset.CompareTo(other.Offset);

    public override bool Equals(object obj) => obj is TextPosition other && this == other;

    public override int GetHashCode() => Offset;
}
