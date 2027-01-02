namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// What is selected, and where the caret is.
/// </summary>
public readonly struct Selection : IEquatable<Selection>
{
    public static readonly Selection Invalid;

    public Selection(TextPosition anchorPosition, TextPosition activePosition, TextPosition insertionPosition)
    {
        AnchorPosition = anchorPosition;
        ActivePosition = activePosition;
        InsertionPosition = insertionPosition;
    }

    public Selection(TextRange extent, bool isReversed = false)
        : this(isReversed ? extent.End : extent.Start, isReversed ? extent.Start : extent.End, isReversed ? extent.Start : extent.End)
    {
    }

    public TextPosition AnchorPosition { get; }

    public TextPosition ActivePosition { get; }

    public TextPosition InsertionPosition { get; }

    public bool IsReversed => ActivePosition < AnchorPosition;

    public bool IsEmpty => ActivePosition == AnchorPosition;

    public TextPosition Start => IsReversed ? ActivePosition : AnchorPosition;

    public TextPosition End => IsReversed ? AnchorPosition : ActivePosition;

    public TextRange Extent => new(Start, End);

    public static bool operator ==(Selection left, Selection right) => left.Equals(right);

    public static bool operator !=(Selection left, Selection right) => !left.Equals(right);

    public bool Equals(Selection other) => AnchorPosition == other.AnchorPosition && ActivePosition == other.ActivePosition && InsertionPosition == other.InsertionPosition;

    public override bool Equals(object obj) => obj is Selection other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(AnchorPosition.Offset, ActivePosition.Offset);
}
