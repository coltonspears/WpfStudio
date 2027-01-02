namespace Microsoft.VisualStudio.Extensibility.Shell.FileDialog;

/// <summary>
/// What a dialog for files looks like.
/// </summary>
public abstract record FileDialogOptionsBase
{
    public string Title { get; init; }

    public string InitialDirectory { get; init; }
}
