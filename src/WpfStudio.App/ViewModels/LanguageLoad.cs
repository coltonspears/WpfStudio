namespace WpfStudio.App.ViewModels;

/// <summary>
/// The part of opening a workspace that goes on while the shell is in use: the language worker reads the projects, and its model
/// replaces the outline shown until then. Used on the UI thread only.
/// </summary>
internal sealed class LanguageLoad : IDisposable
{
    private readonly CancellationTokenSource _stop;

    public LanguageLoad(CancellationToken lifetime)
    {
        _stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        Token = _stop.Token;
    }

    public CancellationToken Token { get; }

    /// <summary>Another load, a reload or the closing of the workspace took its place, so what it still brings is dropped.</summary>
    public bool IsSuperseded { get; private set; }

    /// <summary>Ends once the language services are ready and the views that need them are filled. Faults when the projects could not be loaded.</summary>
    public Task Completion { get; set; } = Task.CompletedTask;

    public void Cancel() => _stop.Cancel();

    public void Supersede()
    {
        IsSuperseded = true;
        _stop.Cancel();
    }

    public void Dispose() => _stop.Dispose();
}
