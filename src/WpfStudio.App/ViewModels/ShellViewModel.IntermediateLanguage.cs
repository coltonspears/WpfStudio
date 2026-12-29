using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.ViewModels;

/// <summary>Show IL: what the compiler makes of the member at the caret, in a read-only tab of its own.</summary>
public sealed partial class ShellViewModel
{
    private CancellationTokenSource? _disassembling;

    [RelayCommand]
    private Task ShowIntermediateLanguageAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsCSharp: true } document)
        {
            Status = "IL is shown for C# files";
            return;
        }
        if (!_workspace.IsConnected)
        {
            Status = WhyNoWorker("Showing IL needs the language worker. Open a solution or restart the language service.");
            return;
        }
        _disassembling?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _disassembling = cancellation;
        const string progress = "Compiling to show the IL…";
        Status = progress;
        try
        {
            var result = await _workspace.GetIntermediateLanguageAsync(new(document.State.Path, document.State.CaretOffset, document.State.Version), cancellation.Token);
            if (result.Path is { } path) await OpenDocumentAsync(path);
            Status = result.Status;
        }
        // Asked again meanwhile: the later one reports.
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested && !_lifetime.IsCancellationRequested) { }
        finally
        {
            EndProgressStatus(progress);
            if (ReferenceEquals(_disassembling, cancellation)) _disassembling = null;
        }
    });
}
