namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// How to save a part of the solution.
/// </summary>
public enum __VSSLNSAVEOPTIONS
{
    SLNSAVEOPT_SaveIfDirty = 0,
    SLNSAVEOPT_PromptSave = 1,
    SLNSAVEOPT_SkipDocs = 2,
    SLNSAVEOPT_SkipProj = 4,
    SLNSAVEOPT_SkipSolution = 8,
    SLNSAVEOPT_SkipUserOptFile = 16,
    SLNSAVEOPT_NoSave = 30,
    SLNSAVEOPT_ForceSave = 32,
    SLNSAVEOPT_DocClose = 64
}
