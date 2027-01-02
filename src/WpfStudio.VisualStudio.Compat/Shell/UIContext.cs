namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A state that the IDE is in, such as having a solution open.
/// </summary>
public sealed class UIContext : System.ComponentModel.INotifyPropertyChanged
{
    private static readonly Dictionary<Guid, UIContext> Known = [];
    private readonly List<Action> _waiting = [];
    private bool _isActive;

    private UIContext(Guid guid)
    {
        Guid = guid;
    }

    public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

    public event EventHandler<UIContextChangedEventArgs> UIContextChanged;

    public Guid Guid { get; }

    public bool IsZombie => false;

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
            {
                return;
            }

            _isActive = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsActive)));
            UIContextChanged?.Invoke(this, UIContextChangedEventArgs.From(value));
            if (value)
            {
                RunWaiting();
            }
        }
    }

    public static UIContext FromUIContextGuid(Guid guid)
    {
        lock (Known)
        {
            if (!Known.TryGetValue(guid, out var context))
            {
                context = new UIContext(guid);
                Known[guid] = context;
            }

            return context;
        }
    }

    public void WhenActivated(Action action)
    {
        if (IsActive)
        {
            action();
        }
        else
        {
            _waiting.Add(action);
        }
    }

    private void RunWaiting()
    {
        var waiting = _waiting.ToArray();
        _waiting.Clear();
        foreach (var action in waiting)
        {
            action();
        }
    }
}
