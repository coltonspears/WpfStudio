namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Shows entries in the Error List.
/// </summary>
public class ErrorListProvider : TaskProvider
{
    public ErrorListProvider(IServiceProvider provider)
        : base(provider)
    {
    }

    public void ForceShowErrors()
    {
        Show();
    }
}
