using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Type hierarchy and Go to base. The hierarchy of the type at the caret (or of a XAML element's type) is shown in the Search pane,
/// where the callers list is, as a tree: the interfaces and base types above the type, the types derived from it below. Go to base
/// jumps from a member to the member it overrides or implements, and from a type to its base type; several are listed in Search.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>The hierarchy the Search pane shows above its list; null when the list shows something else.</summary>
    [ObservableProperty]
    public partial TypeHierarchyViewModel? TypeHierarchy { get; set; }

    private bool _showingHierarchy;
    // The question being answered, so a newer one cancels it: a hierarchy over a large solution can take a moment.
    private CancellationTokenSource? _hierarchyQuestion;

    // Another list replaces the hierarchy; every list says what it is in the title, so a new title means a new list.
    partial void OnSearchResultsTitleChanged(string value)
    {
        if (!_showingHierarchy) TypeHierarchy = null;
    }

    [RelayCommand]
    private Task ShowTypeHierarchyAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { } document || !(document.IsCSharp || document.IsXaml))
        {
            Status = "Place the caret on a C# type or member, or on a XAML element, to see its type hierarchy";
            return;
        }
        if (!_workspace.IsConnected)
        {
            Status = "The type hierarchy is unavailable while the language worker is disconnected.";
            return;
        }
        await AskHierarchyAsync(document, async (request, token) => ShowTypeHierarchy(await _workspace.GetTypeHierarchyAsync(request, token)));
    });

    [RelayCommand]
    private Task GoToBaseAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { } document || !(document.IsCSharp || document.IsXaml))
        {
            Status = "Place the caret on a C# member or type, or on a XAML element, to go to its base";
            return;
        }
        if (!_workspace.IsConnected)
        {
            Status = "Go to base is unavailable while the language worker is disconnected.";
            return;
        }
        var caret = document.State.CaretOffset;
        await AskHierarchyAsync(document, async (request, token) =>
        {
            var result = await _workspace.FindBasesAsync(request, token);
            // The caret moved on while the worker answered: a jump now would pull it back.
            if (!ReferenceEquals(document, ActiveDocument) || document.State.CaretOffset != caret) return;
            await ShowBasesAsync(result);
        });
    });

    /// <summary>Asks about the caret of <paramref name="document"/>, cancelling an earlier question still being answered.</summary>
    private async Task AskHierarchyAsync(EditorViewModel document, Func<TypeHierarchyRequest, CancellationToken, Task> ask)
    {
        TypeHierarchyRequest request;
        if (document.IsXaml)
        {
            var current = document.State;
            request = new(current.Path, current.CaretOffset, current.Version, current.Content, document.XamlProjectPath);
        }
        else
        {
            await document.SyncAsync(_lifetime.Token);
            var current = document.State;
            request = new(current.Path, current.CaretOffset, current.Version);
        }
        await AskHierarchyAsync(request, ask);
    }

    private async Task AskHierarchyAsync(TypeHierarchyRequest request, Func<TypeHierarchyRequest, CancellationToken, Task> ask)
    {
        // Every caller is on the UI thread, so the earlier question is cancelled before its own finally can dispose it.
        var question = new CancellationTokenSource();
        _hierarchyQuestion?.Cancel();
        _hierarchyQuestion = question;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(question.Token, _lifetime.Token);
        try
        {
            await ask(request, linked.Token);
        }
        catch (OperationCanceledException) when (question.IsCancellationRequested && !_lifetime.IsCancellationRequested) { } // A newer question replaced it.
        finally
        {
            if (ReferenceEquals(_hierarchyQuestion, question)) _hierarchyQuestion = null;
            question.Dispose();
        }
    }

    private void ShowTypeHierarchy(TypeHierarchyResult result)
    {
        if (result.Type.Length == 0 || result.Nodes.Count == 0)
        {
            Status = result.Status ?? "There is no type here.";
            return;
        }
        var hierarchy = new TypeHierarchyViewModel(result, OpenHierarchyRowAsync, ShowHierarchyOfRowAsync, CloseTypeHierarchy);
        _showingHierarchy = true;
        try
        {
            ShowResults("Type hierarchy of " + hierarchy.Title, []);
            TypeHierarchy = hierarchy;
        }
        finally
        {
            _showingHierarchy = false;
        }
        Status = "Type hierarchy of " + hierarchy.Title;
    }

    private Task OpenHierarchyRowAsync(TypeHierarchyRow row) => GuardAsync(async () =>
    {
        if (row.Node.Location is { } location) await NavigateAsync(location.Path, location.Line, location.Column);
        else Status = row.ToolTip;
    });

    private Task ShowHierarchyOfRowAsync(TypeHierarchyRow row) => GuardAsync(async () =>
    {
        if (row.IsStart) return;
        if (row.Node.TypeId is not { } id)
        {
            Status = $"{row.Name} cannot be asked about by itself.";
            return;
        }
        if (!_workspace.IsConnected)
        {
            Status = "The type hierarchy is unavailable while the language worker is disconnected.";
            return;
        }
        await AskHierarchyAsync(new TypeHierarchyRequest(row.Node.Location?.Path ?? "", 0, 0, TypeId: id),
            async (request, token) => ShowTypeHierarchy(await _workspace.GetTypeHierarchyAsync(request, token)));
    });

    private void CloseTypeHierarchy()
    {
        if (TypeHierarchy is null) return;
        TypeHierarchy = null;
        SearchResultsTitle = "";
    }

    private async Task ShowBasesAsync(BaseTargetsResult result)
    {
        if (result.Symbol.Length == 0)
        {
            Status = result.Status ?? "Put the caret on a type or member, or inside one.";
            return;
        }
        if (result.Targets.Count == 0)
        {
            Status = result.Status ?? $"{result.Symbol} has no base.";
            return;
        }
        var sources = result.Targets.Where(target => target.Location is not null).ToArray();
        if (sources.Length == 0)
        {
            var assemblies = string.Join(", ", result.Targets.Select(target => target.Assembly).OfType<string>().Distinct(StringComparer.Ordinal));
            Status = $"{result.Symbol} comes from {string.Join(", ", result.Targets.Select(target => target.Name))}, declared in {(assemblies.Length > 0 ? assemblies : "an assembly")}, which has no source in this workspace.";
            return;
        }
        if (sources.Length == 1)
        {
            var location = sources[0].Location!;
            await NavigateAsync(location.Path, location.Line, location.Column);
            Status = sources[0].Name;
            return;
        }
        // Several, as with a method that implements two interfaces' members: pick one in Search.
        ShowResults($"{Count(sources.Length, "base", "bases")} of {result.Symbol}", sources.Select(target => ResultFor(target.Location!, target.Name) with
        {
            Start = 0, ExpectedTextHash = null,
            ProjectName = target.Name + (target.Location!.ProjectName is { Length: > 0 } project ? " · " + project : "")
        }));
        Status = $"{result.Symbol} overrides or implements {sources.Length} members; they are listed in Search";
    }

    private IEnumerable<PaletteEntry> TypeHierarchyCommands()
    {
        yield return Command("Code", "Type hierarchy", ShowTypeHierarchyCommand, shortcut: "Ctrl+Alt+F12", icon: "Tree", detail: "Base types, interfaces and derived types of the type at the caret, or of a XAML element's type");
        yield return Command("Code", "Go to base", GoToBaseCommand, shortcut: "Alt+Home", icon: "ArrowUp", detail: "The member this one overrides or implements, or the type's base type");
    }
}
