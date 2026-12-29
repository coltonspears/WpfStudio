using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Decompilation;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Go to definition, Peek and Go to implementation into framework and package code. When a name is declared in an assembly, the
/// language worker decompiles its type into a read-only file, which opens like any definition, so tabs and Back and Forward work
/// as they do for source. Decompiling runs in the worker and says what it is doing; a newer request cancels the one before it.
/// </summary>
public sealed partial class ShellViewModel
{
    private CancellationTokenSource? _decompiling;

    /// <summary>Whether an editor shows a decompiled file, inside which names are followed through the worker's record of them.</summary>
    private static bool IsDecompiledSource(EditorViewModel document) => document.IsCSharp && DecompiledSources.IsDecompiled(document.State.Path);

    /// <summary>
    /// Goes to the decompiled declaration of the name at <paramref name="caret"/>, or to source when it turns out to have some.
    /// <paramref name="reason"/> is what to say when there is nothing to show either.
    /// </summary>
    private async Task GoToDecompiledAsync(EditorViewModel document, int caret, string? reason)
    {
        var result = await DecompiledDefinitionAsync(document, caret);
        if (!ReferenceEquals(document, ActiveDocument) || document.State.CaretOffset != caret || result is null) return;
        if (result.Locations.Count > 0) await ShowDefinitionsAsync(result.Locations, result.Status);
        else Status = result.Status ?? reason ?? "No source definition found";
    }

    /// <summary>Goes to the type of the variable or member at the caret, in the solution or decompiled.</summary>
    [RelayCommand]
    private Task GoToTypeDefinitionAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsCSharp: true } document || IsDecompiledSource(document))
        {
            Status = "Place the caret on a variable or a member in a C# file to go to its type";
            return;
        }
        await document.SyncAsync(_lifetime.Token);
        int caret = document.State.CaretOffset;
        var result = await DecompiledDefinitionAsync(document, caret, ofType: true);
        if (!ReferenceEquals(document, ActiveDocument) || document.State.CaretOffset != caret || result is null) return;
        if (result.Locations.Count > 0) await ShowDefinitionsAsync(result.Locations, result.Status);
        else Status = result.Status ?? "The type has no source";
    });

    /// <summary>As <see cref="GoToDecompiledAsync"/>, when nothing in the solution implements the member: its decompiled code is the implementation.</summary>
    private async Task GoToDecompiledImplementationAsync(EditorViewModel document, int caret)
    {
        var result = await DecompiledDefinitionAsync(document, caret);
        if (!ReferenceEquals(document, ActiveDocument) || document.State.CaretOffset != caret || result is null) return;
        // A member with source and no implementations stays where it is: only code read from an assembly is shown instead.
        if (result.Locations.Count > 0 && result.Locations.All(location => DecompiledSources.IsDecompiled(location.Path))) await ShowDefinitionsAsync(result.Locations, result.Status);
        else Status = "No implementations found";
    }

    /// <summary>The definition Peek shows for a name with no source: its decompiled declaration, else its signature and documentation.</summary>
    private async Task<(IReadOnlyList<SourceLocation> Definitions, string? Note, QuickInfoResult? Info)> PeekDecompiledAsync(EditorViewModel document, int caret, string? note)
    {
        if (!IsDecompiledSource(document) && await DecompiledDefinitionAsync(document, caret) is { Locations.Count: > 0 } result) return (result.Locations, result.Status, null);
        return ([], note, await document.QuickInfoAsync(caret, _lifetime.Token));
    }

    /// <summary>Go to definition inside a decompiled file, in the shape the other navigation commands read.</summary>
    private async Task<DefinitionResult> DecompiledDefinitionResultAsync(EditorViewModel document) =>
        await DecompiledDefinitionAsync(document, document.State.CaretOffset) is { } result ? new(result.Locations, result.Status) : new([], null);

    /// <summary>
    /// Asks the worker first without decompiling, which answers at once for a file already decompiled, and then, with a status that
    /// names the type, decompiles it. Null when a newer request replaced this one.
    /// </summary>
    private async Task<DecompiledSourceResult?> DecompiledDefinitionAsync(EditorViewModel document, int caret, bool ofType = false)
    {
        if (!_workspace.IsConnected) return new([], "Decompiled sources need the language worker. Open a solution or restart the language service.");
        _decompiling?.Cancel();
        var cancellation = _decompiling = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var state = document.State;
        var request = new DecompiledSourceRequest(state.Path, caret, state.Version, Decompile: false)
        {
            OfType = ofType
        };
        try
        {
            var result = await _workspace.GetDecompiledSourceAsync(request, cancellation.Token);
            if (!result.Pending) return result;
            var progress = $"Decompiling {result.TypeName}…";
            Status = progress;
            try { return await _workspace.GetDecompiledSourceAsync(request with { Decompile = true }, cancellation.Token); }
            finally { EndProgressStatus(progress); }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested && !_lifetime.IsCancellationRequested) { return null; }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            AppendOutput("Decompiled source: " + exception.Message);
            return new([], "The type could not be decompiled. The Output pane has the details.");
        }
        finally
        {
            if (ReferenceEquals(_decompiling, cancellation)) _decompiling = null;
            cancellation.Dispose();
        }
    }
}
