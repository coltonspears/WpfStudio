using System.Collections;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Shows a group of entries.
/// </summary>
public class TaskProvider : IServiceProvider, IDisposable
{
    private readonly IServiceProvider _services;
    private int _suspended;

    public TaskProvider(IServiceProvider provider)
    {
        _services = provider;
        Tasks = new TaskCollection(this);
    }

    public TaskCollection Tasks { get; }

    public string ProviderName { get; set; } = string.Empty;

    public Guid ProviderGuid { get; set; } = Guid.NewGuid();

    public System.Windows.Forms.ImageList ImageList { get; set; }

    internal static ITaskSink Sink { get; set; }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    public void Show()
    {
        Sink?.Show();
    }

    public void BringToFront()
    {
        Show();
    }

    public void Refresh()
    {
        if (_suspended == 0)
        {
            Sink?.Changed(this);
        }
    }

    public void SuspendRefresh()
    {
        _suspended++;
    }

    public void ResumeRefresh()
    {
        if (_suspended > 0 && --_suspended == 0)
        {
            Refresh();
        }
    }

    public bool Navigate(Task task, Guid logicalView)
    {
        if (task is null || string.IsNullOrEmpty(task.Document))
        {
            return false;
        }

        Sink?.Open(task);
        return true;
    }

    object IServiceProvider.GetService(Type serviceType)
    {
        return GetService(serviceType);
    }

    protected virtual object GetService(Type serviceType)
    {
        return (_services ?? ServiceProvider.GlobalProvider).GetService(serviceType);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            Tasks.Clear();
            Sink?.Removed(this);
        }
    }

    public sealed class TaskCollection : IList
    {
        private readonly List<Task> _tasks = [];
        private readonly TaskProvider _owner;

        public TaskCollection(TaskProvider owner)
        {
            _owner = owner;
        }

        public int Count => _tasks.Count;

        bool IList.IsFixedSize => false;

        bool IList.IsReadOnly => false;

        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => this;

        public Task this[int index]
        {
            get => _tasks[index];
            set
            {
                _tasks[index] = value;
                _owner.Refresh();
            }
        }

        object IList.this[int index]
        {
            get => this[index];
            set => this[index] = (Task)value;
        }

        public int Add(Task task)
        {
            _tasks.Add(task);
            _owner.Refresh();
            return _tasks.Count - 1;
        }

        public void Clear()
        {
            var removed = _tasks.ToArray();
            _tasks.Clear();
            foreach (var task in removed)
            {
                task.RemovedCore();
            }

            if (removed.Length > 0)
            {
                _owner.Refresh();
            }
        }

        public bool Contains(Task task)
        {
            return _tasks.Contains(task);
        }

        public void CopyTo(Array array, int index)
        {
            ((ICollection)_tasks).CopyTo(array, index);
        }

        public IEnumerator GetEnumerator()
        {
            return _tasks.GetEnumerator();
        }

        public int IndexOf(Task task)
        {
            return _tasks.IndexOf(task);
        }

        public void Insert(int index, Task task)
        {
            _tasks.Insert(index, task);
            _owner.Refresh();
        }

        public void Remove(Task task)
        {
            if (_tasks.Remove(task))
            {
                task.RemovedCore();
                _owner.Refresh();
            }
        }

        public void RemoveAt(int index)
        {
            Remove(_tasks[index]);
        }

        int IList.Add(object value)
        {
            return Add((Task)value);
        }

        bool IList.Contains(object value)
        {
            return Contains((Task)value);
        }

        int IList.IndexOf(object value)
        {
            return IndexOf((Task)value);
        }

        void IList.Insert(int index, object value)
        {
            Insert(index, (Task)value);
        }

        void IList.Remove(object value)
        {
            Remove((Task)value);
        }
    }
}
