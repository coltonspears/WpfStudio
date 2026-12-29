using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Decompilation;

namespace WpfStudio.App.ViewModels;

/// <summary>Code > Safe delete…: takes a type or member out only when nothing in C# or XAML uses it, and lists the uses otherwise.</summary>
public sealed partial class ShellViewModel
{
    [RelayCommand]
    private Task SafeDeleteAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsCSharp: true, IsReadOnly: false } editor)
        {
            Status = "Place the caret on a C# type or member to delete it";
            return;
        }
        if (!_workspace.IsConnected)
        {
            Status = WhyNoWorker("Safe delete is unavailable while the language worker is disconnected.");
            return;
        }
        if (await ReadSymbolReferencesAsync(editor) is not { } references) return;
        var state = editor.State;
        var definition = await _workspace.FindDefinitionAsync(new(state.Path, state.CaretOffset, state.Version), _lifetime.Token);
        if (!references.SymbolFound || !definition.Resolved || definition.Locations.FirstOrDefault(place => !DecompiledSources.IsDecompiled(place.Path)) is not { } declared)
        {
            Status = "Place the caret on a type or member of this solution to delete it";
            return;
        }
        var name = await TextAtAsync(declared);
        WorkspaceEditResult removal;
        try
        {
            removal = await _workspace.RemoveUnusedCodeAsync(new([new(declared.Path, declared.Start, name, "")]), _lifetime.Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A local or a parameter, or a declaration that is partly generated.
            Status = exception.Message;
            return;
        }
        // A method that calls itself, or a type that names itself, does not keep itself alive.
        var uses = references.Locations.Where(use => !removal.Documents.Any(file => IsRemoved(file, use))).ToArray();
        if (uses.Length > 0)
        {
            PublishSymbolReferences(references with { Locations = uses });
            Status = $"{name} was not deleted: {Count(uses.Length, "place", "places")} still {(uses.Length == 1 ? "uses" : "use")} it";
            return;
        }
        if (references.Warnings.Count > 0) removal = removal with { Warnings = [.. references.Warnings, .. removal.Warnings] };
        Status = await ReviewAndApplyAsync($"Delete {name}", removal) ? $"Deleted {name}, which nothing used" : "Nothing was deleted";
    });

    private static bool IsRemoved(DocumentEdits file, SourceLocation use) =>
        file.Path.Equals(use.Path, StringComparison.OrdinalIgnoreCase) && file.Edits.Any(edit => edit.Start <= use.Start && use.Start + use.Length <= edit.Start + edit.Length);

    /// <summary>The text a location spans, from the open editor when there is one.</summary>
    private async Task<string> TextAtAsync(SourceLocation place)
    {
        var text = FindTab(place.Path) is EditorViewModel open ? open.State.Content : await File.ReadAllTextAsync(place.Path, _lifetime.Token);
        return place.Start + place.Length <= text.Length ? text.Substring(place.Start, place.Length) : "";
    }
}
