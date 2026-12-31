using WpfStudio.Contracts;
using WpfStudio.Runtime.Design;

namespace WpfStudio.App.Features.Designer;

/// <summary>Where the designer learns which libraries a project references.</summary>
/// <param name="Last">What was last known, at once; null when nothing is.</param>
/// <param name="Resolve">What holds now, which can take MSBuild some seconds. Passing true asks MSBuild even when no project file seems to have changed.</param>
public sealed record PreviewReferenceSource(Func<PreviewReferenceSet?> Last, Func<bool, CancellationToken, Task<PreviewReferenceSet>> Resolve);

/// <summary>
/// Learns the project's references while the view is being drawn. Most builds copy every library they need, and their preview has
/// nothing to wait for; one whose preview process missed a library is drawn again when MSBuild has named it.
/// </summary>
public sealed partial class DesignerViewModel
{
    private PreviewReferenceSource? _referenceSource;
    private PreviewReferenceSet? _references;
    private PreviewReferenceSet? _drawnReferences;
    private string? _drawnStatus;
    private CancellationTokenSource? _question;
    private Task _answered = Task.CompletedTask;

    private void AskForReferences(bool again)
    {
        _question?.Cancel();
        _question?.Dispose();
        _question = null;
        if (_referenceSource is not { } source) return;
        // Not tied to one render: typing replaces those, and the answer is the same for the next one.
        _question = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _answered = AskAsync(source, again, _question.Token);
    }

    private async Task AskAsync(PreviewReferenceSource source, bool again, CancellationToken token)
    {
        PreviewReferenceSet answer;
        try
        {
            answer = await source.Resolve(again, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            answer = new([], [], [$"Project references could not be resolved: {exception.Message}"]);
        }
        if (token.IsCancellationRequested) return;
        _references = answer;
        ApplyReferences();
    }

    private async Task WaitForReferencesAsync(long revision, CancellationToken token)
    {
        if (_answered.IsCompleted) return;
        Status = "Resolving project references…";
        await _answered.WaitAsync(token);
        if (Current(revision)) Status = "Rendering preview…";
    }

    /// <summary>Draws the view again when it was drawn without a library MSBuild has named since.</summary>
    private void ApplyReferences()
    {
        // A render under way looks for itself when it is done, and one still to come takes the newest answer.
        if (_disposed || IsBusy || _snapshot is not { } snapshot || IsCompiledPreview || Scenarios.Selected?.Configuration is not null) return;
        if (!IsDrawnWithAll(snapshot, _drawnReferences))
        {
            RenderAsync(debounce: false).Forget(ReportFault);
            return;
        }
        if (Status == _drawnStatus) DescribeSnapshot(snapshot);
    }

    /// <summary>Whether the view would look the same drawn with what is known now.</summary>
    private bool IsDrawnWithAll(PreviewSnapshot snapshot, PreviewReferenceSet? drawn) =>
        PreviewLibraries.Suffice(AssemblyPath, drawn, _references, snapshot.LacksLibraries);

    private void DescribeSnapshot(PreviewSnapshot snapshot)
    {
        string status = snapshot.Status ?? (snapshot.Success ? "Preview ready. Select an element to inspect it." : "Preview could not render; see diagnostics.");
        if (_references?.Warnings is { Count: > 0 } warnings) status += " " + warnings[0];
        Status = _drawnStatus = status;
    }
}
