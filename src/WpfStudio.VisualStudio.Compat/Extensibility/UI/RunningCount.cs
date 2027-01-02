namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// How often a command is running at the moment.
/// </summary>
public sealed class RunningCount : NotifyPropertyChangedObject
{
    private int _value;

    public int Value => _value;

    public bool IsZero => _value == 0;

    internal void Change(int by)
    {
        Interlocked.Add(ref _value, by);
        RaiseNotifyPropertyChangedEvent(nameof(Value));
        RaiseNotifyPropertyChangedEvent(nameof(IsZero));
    }
}
