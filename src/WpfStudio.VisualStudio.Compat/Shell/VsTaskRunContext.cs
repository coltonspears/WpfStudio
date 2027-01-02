namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Where and how urgently a task runs.
/// </summary>
public enum VsTaskRunContext
{
    BackgroundThread = 0,
    UIThreadSend = 1,
    UIThreadBackgroundPriority = 2,
    UIThreadIdlePriority = 3,
    CurrentContext = 4,
    BackgroundThreadLowIOPriority = 5,
    UIThreadNormalPriority = 6
}
