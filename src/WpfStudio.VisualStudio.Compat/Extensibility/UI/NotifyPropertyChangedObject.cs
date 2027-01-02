using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// Something whose changes windows show.
/// </summary>
public abstract class NotifyPropertyChangedObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    protected bool SetProperty<T>(ref T storage, T value, [CallerMemberName] string propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value))
        {
            return false;
        }

        storage = value;
        RaiseNotifyPropertyChangedEvent(propertyName);

        return true;
    }

    protected void RaiseNotifyPropertyChangedEvent([CallerMemberName] string propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
