using System.ComponentModel;

namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// A command with a text that can be shown or hidden.
/// </summary>
public abstract class PlaceholderCommand : IDisposable, IDisposableObservable, ICommand, INotifyPropertyChanged
{
    protected PlaceholderCommand(string id)
    {
        Id = id;
    }

    public event PropertyChangedEventHandler PropertyChanged;

    public string Id { get; }

    public string DisplayName
    {
        get;
        set => Set(ref field, value, nameof(DisplayName));
    }

    public string TooltipText
    {
        get;
        set => Set(ref field, value, nameof(TooltipText));
    }

    public bool IsVisible => VisibleState ?? true;

    public bool IsDisposed { get; private set; }

    /// <summary>
    /// Whether the extension shows or hides it. Null leaves it to the configuration.
    /// </summary>
    internal bool? VisibleState { get; private set; }

    public void SetVisibilityState(bool? state)
    {
        VisibleState = state;
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsVisible)));
    }

    public virtual Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose()
    {
        if (!IsDisposed)
        {
            IsDisposed = true;
            Dispose(true);
            GC.SuppressFinalize(this);
        }
    }

    protected virtual void Dispose(bool isDisposing)
    {
    }

    protected virtual void OnPropertyChanged(PropertyChangedEventArgs e) => PropertyChanged?.Invoke(this, e);

    private protected void Set<T>(ref T storage, T value, string name)
    {
        if (!EqualityComparer<T>.Default.Equals(storage, value))
        {
            storage = value;
            OnPropertyChanged(new PropertyChangedEventArgs(name));
        }
    }
}
