using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using StreamJsonRpc;

namespace Microsoft.VisualStudio.Language.CodeLens.Remoting;

/// <summary>
/// Calls the methods of <see cref="ICodeLensCallbackListener"/>s. In Visual Studio those are in another process.
/// </summary>
[CLSCompliant(false)]
public interface ICodeLensCallbackService
{
    /// <summary>
    /// The connection to the listeners.
    /// </summary>
    /// <param name="dataPointProvider">Who calls.</param>
    JsonRpc GetCallbackJsonRpc(IAsyncCodeLensDataPointProvider dataPointProvider);

    /// <summary>
    /// The connection to the listeners.
    /// </summary>
    /// <param name="dataPoint">Who calls.</param>
    JsonRpc GetCallbackJsonRpc(IAsyncCodeLensDataPoint dataPoint);

    /// <summary>
    /// Calls a method.
    /// </summary>
    /// <param name="dataPointProvider">Who calls.</param>
    /// <param name="targetName">The method's name.</param>
    /// <param name="arguments">What it gets.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task InvokeAsync(IAsyncCodeLensDataPointProvider dataPointProvider, string targetName, IReadOnlyList<object>? arguments = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Calls a method.
    /// </summary>
    /// <param name="dataPoint">Who calls.</param>
    /// <param name="targetName">The method's name.</param>
    /// <param name="arguments">What it gets.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task InvokeAsync(IAsyncCodeLensDataPoint dataPoint, string targetName, IReadOnlyList<object>? arguments = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Calls a method that answers.
    /// </summary>
    /// <typeparam name="TResult">The answer.</typeparam>
    /// <param name="dataPointProvider">Who calls.</param>
    /// <param name="targetName">The method's name.</param>
    /// <param name="arguments">What it gets.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task<TResult> InvokeAsync<TResult>(IAsyncCodeLensDataPointProvider dataPointProvider, string targetName, IReadOnlyList<object>? arguments = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Calls a method that answers.
    /// </summary>
    /// <typeparam name="TResult">The answer.</typeparam>
    /// <param name="dataPoint">Who calls.</param>
    /// <param name="targetName">The method's name.</param>
    /// <param name="arguments">What it gets.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task<TResult> InvokeAsync<TResult>(IAsyncCodeLensDataPoint dataPoint, string targetName, IReadOnlyList<object>? arguments = null, CancellationToken cancellationToken = default);
}
