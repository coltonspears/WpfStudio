namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// How far the start of a package is.
/// </summary>
public class ServiceProgressData
{
    public ServiceProgressData(string waitMessage)
        : this(waitMessage, null, 0, 0)
    {
    }

    public ServiceProgressData(string waitMessage, string progressText, int currentStep, int totalSteps)
        : this(waitMessage, progressText, currentStep, totalSteps, false)
    {
    }

    public ServiceProgressData(string waitMessage, string progressText, int currentStep, int totalSteps, bool isCancelable)
    {
        WaitMessage = waitMessage;
        ProgressText = progressText;
        CurrentStep = currentStep;
        TotalSteps = totalSteps;
        IsCancelable = isCancelable;
    }

    public string WaitMessage { get; }

    public string ProgressText { get; }

    public int CurrentStep { get; }

    public int TotalSteps { get; }

    public bool IsCancelable { get; }
}
