using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>Go to symbol, Go to implementation and Back/Forward navigation history.</summary>
public sealed partial class ShellViewModel
{
    private readonly NavigationHistory _history = new();
    private int _historyReplays; // A count: Back and Forward are separate commands, so two replays can overlap across their awaits.

    private NavigationLocation? CurrentLocation() =>
        ActiveDocument is { } document ? new(document.State.Path, document.State.CaretOffset, document.State.CaretLine) : null;

    /// <summary>Remembers the caret before a jump so Back can return to it.</summary>
    private void RecordNavigationOrigin()
    {
        if (_historyReplays == 0 && CurrentLocation() is { } origin) _history.Record(origin);
        RecordJumpPlace();
    }

    [RelayCommand]
    private Task NavigateBackAsync() => GuardAsync(async () =>
    {
        if (_history.GoBack(CurrentLocation()) is { } target) await ReplayLocationAsync(target);
        else Status = "No earlier location";
    });

    [RelayCommand]
    private Task NavigateForwardAsync() => GuardAsync(async () =>
    {
        if (_history.GoForward(CurrentLocation()) is { } target) await ReplayLocationAsync(target);
        else Status = "No later location";
    });

    private async Task ReplayLocationAsync(NavigationLocation target)
    {
        if (!File.Exists(target.Path) && _store.Find(target.Path) is null)
        {
            Status = "That location's file no longer exists";
            return;
        }
        _historyReplays++;
        try
        {
            await OpenDocumentAsync(target.Path);
            if (ActiveDocument is { } document && document.State.Path.Equals(target.Path, StringComparison.OrdinalIgnoreCase))
                document.Navigate(Math.Min(target.Offset, document.State.Content.Length));
        }
        finally
        {
            _historyReplays--;
        }
    }

    [RelayCommand]
    private void GoToSymbol() => Palette.OpenSymbols();

    [RelayCommand]
    private Task GoToImplementationAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsCSharp: true } document)
        {
            Status = "Place the caret on a C# type or member to find its implementations";
            return;
        }
        if (!_workspace.IsConnected)
        {
            Status = "Implementations are unavailable while the language worker is disconnected.";
            return;
        }
        if (IsDecompiledSource(document))
        {
            await GoToDecompiledAsync(document, document.State.CaretOffset, null);
            return;
        }
        await document.SyncAsync(_lifetime.Token);
        var state = document.State;
        var results = await _workspace.FindImplementationsAsync(new(state.Path, state.CaretOffset, state.Version), _lifetime.Token);
        if (results.Count == 0)
        {
            await GoToDecompiledImplementationAsync(document, state.CaretOffset);
            return;
        }
        if (results.Count == 1)
        {
            await NavigateAsync(results[0].Path, results[0].Line, results[0].Column);
            return;
        }
        ShowResults(Count(results.Count, "implementation", "implementations"), results.Select(location => ResultFor(location, "Implementation") with { Start = 0, ExpectedTextHash = null }));
        Status = $"{results.Count} implementation(s)";
    });
}
