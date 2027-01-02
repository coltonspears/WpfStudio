namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Where a search looks.
/// </summary>
public interface ISolutionSearchOptions
{
    bool SearchFileContents { get; }

    bool SearchExternalItems { get; }
}
