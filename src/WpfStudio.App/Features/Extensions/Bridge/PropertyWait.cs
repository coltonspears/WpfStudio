using System.ComponentModel;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// Waits for an object to get into a state.
/// </summary>
internal static class PropertyWait
{
    /// <summary>
    /// Waits until something is true of an object that tells of its changes.
    /// </summary>
    /// <param name="source">The object.</param>
    /// <param name="isTrue">What has to be true. It is asked after each change.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    public static async Task WaitUntilAsync(this INotifyPropertyChanged source, Func<bool> isTrue, CancellationToken cancellationToken = default)
    {
        if (isTrue())
        {
            return;
        }

        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.PropertyChanged += OnChanged;
        try
        {
            await reached.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            source.PropertyChanged -= OnChanged;
        }

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (isTrue())
            {
                reached.TrySetResult();
            }
        }
    }
}
