namespace Microsoft.VisualStudio.Extensibility.Shell.FileDialog;

/// <summary>
/// The kinds of files that a dialog offers.
/// </summary>
public class DialogFilters
{
    public DialogFilters(params DialogFilter[] filters)
    {
        Filters = filters;
    }

    public DialogFilters(IReadOnlyCollection<DialogFilter> filters)
    {
        Filters = filters;
    }

    public IReadOnlyCollection<DialogFilter> Filters { get; }

    public int DefaultFilterIndex { get; init; }
}
