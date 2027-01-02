using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// Brings calls of extensions, which come from every thread, to the UI thread.
/// </summary>
internal static class UiDispatcherEx
{
    /// <summary>
    /// Does something on the UI thread and gives its result back.
    /// </summary>
    /// <typeparam name="T">The result.</typeparam>
    /// <param name="ui">The UI thread.</param>
    /// <param name="work">What to do.</param>
    /// <param name="cancellationToken">Stops waiting for the UI thread.</param>
    public static async Task<T> RunAsync<T>(this IUiDispatcher ui, Func<Task<T>> work, CancellationToken cancellationToken = default)
    {
        var started = Task.FromCanceled<T>(new CancellationToken(canceled: true));
        await ui.InvokeAsync(
            () =>
            {
                started = work();
            },
            cancellationToken);

        return await started;
    }

    /// <summary>
    /// Reads something on the UI thread.
    /// </summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="ui">The UI thread.</param>
    /// <param name="read">Reads it.</param>
    /// <param name="cancellationToken">Stops waiting for the UI thread.</param>
    public static Task<T> ReadAsync<T>(this IUiDispatcher ui, Func<T> read, CancellationToken cancellationToken = default) =>
        ui.RunAsync(() => Task.FromResult(read()), cancellationToken);
}
