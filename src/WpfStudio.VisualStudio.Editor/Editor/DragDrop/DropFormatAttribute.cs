using System;
using System.ComponentModel.Composition;

namespace Microsoft.VisualStudio.Text.Editor.DragDrop;

/// <summary>
/// The kind of data that a drop handler takes.
/// </summary>
/// <param name="dropFormats">The name of the format.</param>
[MetadataAttribute]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class DropFormatAttribute(string dropFormats) : Attribute
{
    /// <summary>
    /// The name of the format.
    /// </summary>
    public string DropFormats { get; } = dropFormats;
}
