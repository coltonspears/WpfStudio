namespace Microsoft.VisualStudio.Extensibility.Shell.FileDialog;

/// <summary>
/// A kind of files that a dialog offers.
/// </summary>
public class DialogFilter
{
    public DialogFilter(string displayValue, params string[] filters)
    {
        DisplayValue = displayValue;
        Filters = filters;
    }

    public string DisplayValue { get; }

    public IReadOnlyCollection<string> Filters { get; }
}
