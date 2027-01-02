using System.Collections.Generic;

namespace Microsoft.VisualStudio.Language.CodeLens.Remoting;

/// <summary>
/// What shows after a click on the text above a declaration.
/// </summary>
public sealed class CodeLensDetailsDescriptor
{
    /// <summary>
    /// The columns of the table.
    /// </summary>
    public IEnumerable<CodeLensDetailHeaderDescriptor>? Headers { get; set; }

    /// <summary>
    /// The rows of the table.
    /// </summary>
    public IEnumerable<CodeLensDetailEntryDescriptor>? Entries { get; set; }

    /// <summary>
    /// Descriptions that the extension draws itself, instead of a table.
    /// </summary>
    public IEnumerable<object>? CustomData { get; set; }

    /// <summary>
    /// The commands below.
    /// </summary>
    public IEnumerable<CodeLensDetailPaneCommand>? PaneNavigationCommands { get; set; }
}
