using System.Windows.Input;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// A row of the table about a declaration.
/// </summary>
/// <param name="Cells">A text for each column.</param>
/// <param name="ToolTip">More about it, for the pointer.</param>
/// <param name="OpenCommand">What a click does.</param>
public sealed record LensRow(IReadOnlyList<LensCell> Cells, string? ToolTip, ICommand OpenCommand);
