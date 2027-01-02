using System.Windows;
using Microsoft.VisualStudio.Utilities;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// How the size of a margin is meant.
/// </summary>
/// <param name="gridUnitType">How the size of a margin is meant.</param>
public sealed class GridUnitTypeAttribute(GridUnitType gridUnitType) : SingletonBaseMetadataAttribute
{
    /// <summary>
    /// How the size of a margin is meant.
    /// </summary>
    public GridUnitType GridUnitType { get; } = gridUnitType;
}
