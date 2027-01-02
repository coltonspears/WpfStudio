using System;

namespace Microsoft.VisualStudio.Text.Editor.DragDrop;

/// <summary>
/// What happens to something that is dropped here.
/// </summary>
[Flags]
public enum DragDropPointerEffects
{
    /// <summary>
    /// It can't be dropped.
    /// </summary>
    None = 0,

    /// <summary>
    /// It is copied.
    /// </summary>
    Copy = 1,

    /// <summary>
    /// It is linked.
    /// </summary>
    Link = 2,

    /// <summary>
    /// It is moved.
    /// </summary>
    Move = 4,

    /// <summary>
    /// The editor scrolls.
    /// </summary>
    Scroll = 8,

    /// <summary>
    /// The editor shows where it would go.
    /// </summary>
    Track = 16,

    /// <summary>
    /// All of these.
    /// </summary>
    All = 31,
}
