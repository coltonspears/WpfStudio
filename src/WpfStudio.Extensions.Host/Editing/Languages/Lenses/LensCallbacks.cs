using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.CodeLens;
using Microsoft.VisualStudio.Language.CodeLens.Remoting;
using Nerdbank.Streams;
using StreamJsonRpc;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lenses;

/// <summary>
/// Lets what an extension says about declarations call back into the extension's other part. In Visual Studio that is another process, so
/// what they tell each other goes through a connection here as well: an extension must not find objects that it couldn't find there.
/// </summary>
[Export(typeof(ICodeLensCallbackService))]
internal sealed class LensCallbacks : ICodeLensCallbackService
{
    private readonly Lazy<JsonRpc> _connection;

    /// <summary>
    /// Waits for the first call.
    /// </summary>
    public LensCallbacks() => _connection = new Lazy<JsonRpc>(Connect);

    /// <summary>
    /// Those that are called.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<ICodeLensCallbackListener>> Listeners { get; init; }

    /// <inheritdoc/>
    public JsonRpc GetCallbackJsonRpc(IAsyncCodeLensDataPointProvider dataPointProvider) => _connection.Value;

    /// <inheritdoc/>
    public JsonRpc GetCallbackJsonRpc(IAsyncCodeLensDataPoint dataPoint) => _connection.Value;

    /// <inheritdoc/>
    public Task InvokeAsync(IAsyncCodeLensDataPointProvider dataPointProvider, string targetName, IReadOnlyList<object>? arguments = null, CancellationToken cancellationToken = default) =>
        _connection.Value.InvokeWithCancellationAsync(targetName, arguments, cancellationToken);

    /// <inheritdoc/>
    public Task InvokeAsync(IAsyncCodeLensDataPoint dataPoint, string targetName, IReadOnlyList<object>? arguments = null, CancellationToken cancellationToken = default) =>
        _connection.Value.InvokeWithCancellationAsync(targetName, arguments, cancellationToken);

    /// <inheritdoc/>
    public Task<TResult> InvokeAsync<TResult>(IAsyncCodeLensDataPointProvider dataPointProvider, string targetName, IReadOnlyList<object>? arguments = null, CancellationToken cancellationToken = default) =>
        _connection.Value.InvokeWithCancellationAsync<TResult>(targetName, arguments, cancellationToken);

    /// <inheritdoc/>
    public Task<TResult> InvokeAsync<TResult>(IAsyncCodeLensDataPoint dataPoint, string targetName, IReadOnlyList<object>? arguments = null, CancellationToken cancellationToken = default) =>
        _connection.Value.InvokeWithCancellationAsync<TResult>(targetName, arguments, cancellationToken);

    private JsonRpc Connect()
    {
        var (near, far) = FullDuplexStream.CreatePair();
        var answering = new JsonRpc(far);
        foreach (var listener in Listeners)
        {
            answering.AddLocalRpcTarget(listener.Value);
        }

        answering.StartListening();
        var calling = new JsonRpc(near);
        calling.StartListening();

        return calling;
    }
}
