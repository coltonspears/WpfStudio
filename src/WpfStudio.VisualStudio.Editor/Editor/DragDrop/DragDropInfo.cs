using System;
using System.Windows;

namespace Microsoft.VisualStudio.Text.Editor.DragDrop;

/// <summary>
/// What is being dragged over an editor.
/// </summary>
/// <param name="location">Where it is over the editor.</param>
/// <param name="keyStates">The keys and buttons that are pressed.</param>
/// <param name="data">What is dragged.</param>
/// <param name="isInternal">It comes from an editor of this window.</param>
/// <param name="source">Where it comes from.</param>
/// <param name="allowedEffects">What may happen to it.</param>
/// <param name="bufferPosition">Where it is in the text.</param>
public class DragDropInfo(
    Point location,
    DragDropKeyStates keyStates,
    IDataObject data,
    bool isInternal,
    object source,
    DragDropEffects allowedEffects,
    VirtualSnapshotPoint bufferPosition) : IEquatable<DragDropInfo>
{
    /// <summary>
    /// Where it is over the editor.
    /// </summary>
    public Point Location { get; } = location;

    /// <summary>
    /// The keys and buttons that are pressed.
    /// </summary>
    public DragDropKeyStates KeyStates { get; } = keyStates;

    /// <summary>
    /// What is dragged.
    /// </summary>
    public IDataObject Data { get; } = data;

    /// <summary>
    /// It comes from an editor of this window.
    /// </summary>
    public bool IsInternal { get; } = isInternal;

    /// <summary>
    /// Where it comes from.
    /// </summary>
    public object Source { get; } = source;

    /// <summary>
    /// What may happen to it.
    /// </summary>
    public DragDropEffects AllowedEffects { get; } = allowedEffects;

    /// <summary>
    /// Where it is in the text.
    /// </summary>
    public VirtualSnapshotPoint VirtualBufferPosition { get; } = bufferPosition;

    /// <summary>
    /// Both describe the same.
    /// </summary>
    public static bool operator ==(DragDropInfo first, DragDropInfo second) => Equals(first, second);

    /// <summary>
    /// They differ.
    /// </summary>
    public static bool operator !=(DragDropInfo first, DragDropInfo second) => !Equals(first, second);

    /// <inheritdoc/>
    public bool Equals(DragDropInfo other) =>
        other is not null
        && Location == other.Location
        && KeyStates == other.KeyStates
        && Data == other.Data
        && IsInternal == other.IsInternal
        && Source == other.Source
        && AllowedEffects == other.AllowedEffects
        && VirtualBufferPosition == other.VirtualBufferPosition;

    /// <inheritdoc/>
    public override bool Equals(object obj) => Equals(obj as DragDropInfo);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Location, KeyStates, Data, IsInternal, Source, AllowedEffects, VirtualBufferPosition);
}
