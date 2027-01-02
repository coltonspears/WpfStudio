namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Shows two files side by side.
/// </summary>
public interface IVsDifferenceService
{
    IVsWindowFrame OpenComparisonWindow(string leftFileMoniker, string rightFileMoniker);

    IVsWindowFrame OpenComparisonWindow2(string leftFileMoniker, string rightFileMoniker, string caption, string Tooltip, string leftLabel, string rightLabel, string inlineLabel, string roles, uint grfDiffOptions);
}
