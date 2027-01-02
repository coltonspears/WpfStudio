namespace Microsoft.VisualStudio.RpcContracts.ProgressReporting;

/// <summary>
/// How far something is.
/// </summary>
public class ProgressStatus
{
    public ProgressStatus(int? percentComplete, string description)
    {
        PercentComplete = percentComplete;
        Description = description;
    }

    public int? PercentComplete { get; }

    public string Description { get; }
}
