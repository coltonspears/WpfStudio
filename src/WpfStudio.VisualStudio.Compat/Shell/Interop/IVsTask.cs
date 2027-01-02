namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A job that the task service runs.
/// </summary>
public interface IVsTask
{
    object GetResult();

    void Start();

    void Cancel();

    bool IsCanceled { get; }

    bool IsCompleted { get; }

    bool IsFaulted { get; }

    string Description { get; set; }

    object AsyncState { get; }
}
