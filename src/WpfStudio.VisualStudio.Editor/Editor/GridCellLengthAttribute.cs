using Microsoft.VisualStudio.Utilities;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// The size of a margin.
/// </summary>
/// <param name="gridCellLength">The size of a margin.</param>
public sealed class GridCellLengthAttribute(double gridCellLength) : SingletonBaseMetadataAttribute
{
    /// <summary>
    /// The size of a margin.
    /// </summary>
    public double GridCellLength { get; } = gridCellLength;
}
