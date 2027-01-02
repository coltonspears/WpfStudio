namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// The kinds of marks in a text.
/// </summary>
public enum MARKERTYPE
{
    MARKER_INVISIBLE = 0,
    MARKER_READONLY = 1,
    MARKER_SHORTCUT = 2,
    MARKER_BOOKMARK = 3,
    MARKER_COMPILE_ERROR = 4,
    MARKER_CODESENSE_ERROR = 5,
    MARKER_OTHER_ERROR = 6,
    MARKER_REGION_COLLAPSED = 7,
    MARKER_REGION_EXPANDED = 8,
    MARKER_LIST_LOCATION = 9,
    DEF_MARKER_COUNT = 10,
}
