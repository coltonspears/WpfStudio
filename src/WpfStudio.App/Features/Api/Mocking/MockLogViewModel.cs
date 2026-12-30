using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Mocking;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The requests the mock server received, newest first.
/// </summary>
public sealed partial class MockLogViewModel : ObservableObject
{
    /// <summary>
    /// The most requests that are kept. Older ones are dropped.
    /// </summary>
    public const int Limit = 500;

    private SynchronizationContext? _listThread;

    /// <summary>
    /// The requests, newest first.
    /// </summary>
    public ObservableCollection<MockLogEntryViewModel> Entries { get; } = [];

    /// <summary>
    /// The request whose headers and body are shown.
    /// </summary>
    [ObservableProperty]
    public partial MockLogEntryViewModel? Selected { get; set; }

    [RelayCommand]
    private void Clear()
    {
        Entries.Clear();
        Selected = null;
    }

    /// <summary>
    /// Has the list changed on the calling thread from now on, whichever thread a request is received on.
    /// </summary>
    internal void ChangeOnThisThread() => _listThread ??= SynchronizationContext.Current;

    /// <summary>
    /// Adds a request, from any thread.
    /// </summary>
    internal void Add(MockLogEntry entry)
    {
        if (_listThread is null)
        {
            Insert(entry);
            return;
        }

        _listThread.Post(_ => Insert(entry), null);
    }

    // Locked as well, for a context that posts to the thread pool, as test runners do.
    private void Insert(MockLogEntry entry)
    {
        lock (Entries)
        {
            Entries.Insert(0, new MockLogEntryViewModel(entry));
            while (Entries.Count > Limit)
            {
                Entries.RemoveAt(Entries.Count - 1);
            }
        }
    }
}
