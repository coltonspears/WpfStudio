namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Whether a range grows when text is typed at its ends.
/// </summary>
public enum TextRangeTrackingMode
{
    ExtendNone = 0,
    EdgeExclusive = 0,
    ExtendForwardAndBackward = 1,
    EdgeInclusive = 1,
    EdgePositive = 2,
    ExtendForward = 2,
    EdgeNegative = 3,
    ExtendBackward = 3,
    Custom = 4
}
