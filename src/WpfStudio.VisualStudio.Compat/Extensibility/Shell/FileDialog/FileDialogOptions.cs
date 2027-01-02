namespace Microsoft.VisualStudio.Extensibility.Shell.FileDialog;

/// <summary>
/// What a dialog for files looks like.
/// </summary>
public record FileDialogOptions : FileDialogOptionsBase
{
    public DialogFilters Filters { get; init; }

    public string InitialFileName { get; init; }
}
