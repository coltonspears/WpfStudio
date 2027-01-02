namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// A strip beside the text.
/// </summary>
public readonly struct MarginPlacement : IEquatable<MarginPlacement>
{
    private readonly string _name;

    internal MarginPlacement(string name)
    {
        _name = name;
    }

    /// <summary>
    /// One that isn't in the list.
    /// </summary>
    /// <param name="name">Its name.</param>
    public static MarginPlacement Custom(string name) => new(name);

    /// <summary>
    /// The strip of an extension.
    /// </summary>
    /// <typeparam name="T">What makes it.</typeparam>
    public static MarginPlacement FromTextViewMarginProvider<T>() => new(typeof(T).FullName);

    public static implicit operator string(MarginPlacement value) => value.ToString();

    public static implicit operator MarginPlacement(string name) => new(name);

    public static bool operator ==(MarginPlacement left, MarginPlacement right) => left.Equals(right);

    public static bool operator !=(MarginPlacement left, MarginPlacement right) => !left.Equals(right);

    public bool Equals(MarginPlacement other) => ToString() == other.ToString();

    public override bool Equals(object obj) => obj is MarginPlacement other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _name ?? "";

    /// <summary>
    /// Those that are always there.
    /// </summary>
    public static class KnownValues
    {
        public static MarginPlacement ChrMargin => new("ChrMargin");

        public static MarginPlacement ColMargin => new("ColMargin");

        public static MarginPlacement FileHealthIndicator => new("FileHealthIndicator");

        public static MarginPlacement Glyph => new("Glyph");

        public static MarginPlacement HorizontalScrollBar => new("HorizontalScrollBar");

        public static MarginPlacement IndentationCharacterMargin => new("IndentationCharacterMargin");

        public static MarginPlacement InsertModeMargin => new("InsertModeMargin");

        public static MarginPlacement LineEndingMargin => new("LineEndingMargin");

        public static MarginPlacement LineNumber => new("LineNumber");

        public static MarginPlacement Outlining => new("Outlining");

        public static MarginPlacement OverviewChangeTracking => new("OverviewChangeTracking");

        public static MarginPlacement OverviewError => new("OverviewError");

        public static MarginPlacement OverviewMark => new("OverviewMark");

        public static MarginPlacement OverviewSourceImage => new("OverviewSourceImage");

        public static MarginPlacement RowMargin => new("RowMargin");

        public static MarginPlacement SelectionStateMargin => new("SelectionStateMargin");

        public static MarginPlacement Spacer => new("Spacer");

        public static MarginPlacement Suggestion => new("Suggestion");

        public static MarginPlacement VerticalScrollBar => new("VerticalScrollBar");

        public static MarginPlacement ZoomControl => new("ZoomControl");
    }
}
