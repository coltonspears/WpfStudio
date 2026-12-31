using System.IO;
using System.Text.Json;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The file beside the API client's collections that keeps the mock server's routes and settings. A save replaces the
/// one before it that is still waiting, and none starts once WpfStudio is closing.
/// </summary>
internal sealed class MockDefinitionFile(ApiStore store, IStatusReporter status, CancellationToken lifetime)
{
    private MockDefinition _saved = new();
    private CancellationTokenSource? _pending;

    /// <summary>
    /// Reads the file. Without one, or with one that cannot be read, there are no routes.
    /// </summary>
    public async Task<MockDefinition> ReadAsync()
    {
        try
        {
            _saved = await store.ReadSettingsAsync<MockDefinition>(MockDefinition.FileName, lifetime) ?? _saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            status.Report("The mock routes could not be read: " + error.Message);
        }
        catch (OperationCanceledException)
        {
            // WpfStudio is closing, so nobody is left to show the routes to.
        }

        return _saved;
    }

    /// <summary>
    /// A copy of what the file holds, to change and save. It keeps the fields that only a newer build knows.
    /// </summary>
    public MockDefinition CopySaved() => ApiJson.Clone(_saved);

    /// <summary>
    /// Saves after <paramref name="delay"/> what <paramref name="prepare"/> returns then, unless another save is asked
    /// for in the meantime.
    /// </summary>
    public void SaveLater(TimeSpan delay, Func<MockDefinition> prepare)
    {
        if (lifetime.IsCancellationRequested)
        {
            return;
        }

        _pending?.Cancel();
        _pending?.Dispose();
        _pending = CancellationTokenSource.CreateLinkedTokenSource(lifetime);

        SaveLaterAsync(delay, prepare, _pending.Token)
            .Forget(fault => status.Report("The mock routes could not be saved: " + fault.Message));
    }

    /// <summary>
    /// Saves what <paramref name="prepare"/> returns, in place of a save that is still waiting.
    /// </summary>
    public async Task SaveNowAsync(Func<MockDefinition> prepare)
    {
        if (lifetime.IsCancellationRequested)
        {
            return;
        }

        _pending?.Cancel();
        await WriteAsync(prepare(), lifetime);
    }

    private async Task SaveLaterAsync(
        TimeSpan delay,
        Func<MockDefinition> prepare,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await Task.Delay(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await WriteAsync(prepare(), cancellationToken);
    }

    private async Task WriteAsync(MockDefinition definition, CancellationToken cancellationToken = default)
    {
        try
        {
            await store.WriteSettingsAsync(MockDefinition.FileName, definition, cancellationToken);
            _saved = definition;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            status.Report("The mock routes could not be saved: " + error.Message);
        }
        catch (OperationCanceledException)
        {
            // A newer save took this one's place, or WpfStudio is closing.
        }
    }
}
