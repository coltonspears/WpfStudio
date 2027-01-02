using System.Collections;

namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// A part of a text.
/// </summary>
public readonly struct TextRange : IReadOnlyList<char>
{
    private readonly int _start;

    public TextRange(ITextDocumentSnapshot document, int start, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start + length, document.Length, nameof(length));
        Document = document;
        _start = start;
        Length = length;
    }

    public TextRange(TextPosition start, int length)
        : this(start.Document, start.Offset, length)
    {
    }

    public TextRange(TextPosition start, TextPosition end)
        : this(start.Document, start.Offset, end.Offset - start.Offset)
    {
    }

    public ITextDocumentSnapshot Document { get; }

    public TextPosition Start => new(Document, _start);

    public TextPosition End => new(Document, _start + Length);

    public int Length { get; }

    public bool IsEmpty => Length == 0;

    /// <inheritdoc/>
    int IReadOnlyCollection<char>.Count => Length;

    public char this[int index] => Document[_start + index];

    public static bool operator ==(TextRange left, TextRange right) => left.Document == right.Document && left._start == right._start && left.Length == right.Length;

    public static bool operator !=(TextRange left, TextRange right) => !(left == right);

    public bool Contains(int position) => position >= _start && position < _start + Length;

    public bool Contains(TextPosition position) => Contains(position.Offset);

    public bool Contains(TextRange range) => range._start >= _start && range._start + range.Length <= _start + Length;

    public void CopyTo(Span<char> destination)
    {
        for (var index = 0; index < Length; index++)
        {
            destination[index] = this[index];
        }
    }

    public TextRange? Intersection(TextRange other)
    {
        var start = Math.Max(_start, other._start);
        var end = Math.Min(_start + Length, other._start + other.Length);

        return start <= end ? new TextRange(Document, start, end - start) : null;
    }

    public TextRange? Overlap(TextRange other) => Intersection(other) is { IsEmpty: false } overlap ? overlap : null;

    public bool IntersectsWith(TextRange other) => Intersection(other) is not null;

    public bool OverlapsWith(TextRange other) => Overlap(other) is not null;

    public TextRange Slice(int start, int length) => new(Document, _start + start, length);

    public TextRange TranslateTo(ITextDocumentSnapshot targetDocumentVersion, TextRangeTrackingMode rangeTrackingMode) => targetDocumentVersion.TranslateRangeTo(this, rangeTrackingMode);

    public override bool Equals(object obj) => obj is TextRange other && this == other;

    public override int GetHashCode() => HashCode.Combine(_start, Length);

    public override string ToString() => string.Create(Length, this, (text, range) => range.CopyTo(text));

    public IEnumerator<char> GetEnumerator()
    {
        for (var index = 0; index < Length; index++)
        {
            yield return this[index];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
