using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.App.Features.XamlExtract;

/// <summary>A place a problem is at, as a link: the file and line, and the code there.</summary>
public sealed record XamlExtractPlaceRow(SourceLocation Location, ICommand GoTo)
{
    public string Where => $"{Path.GetFileName(Location.Path)}, line {Location.Line}";
    public string Code => Location.LineText ?? "";
}

/// <summary>A problem as the form shows it: what it says with the current choices, whether it stops the extraction, and its places.</summary>
public sealed record XamlExtractProblemRow(string Message, bool Stops, IReadOnlyList<XamlExtractPlaceRow> Places);

/// <summary>
/// The Extract to UserControl form: the new control's name, checked as it is typed, its folder and the namespace that follows,
/// whether this view's resources are copied, what will change, and the problems the worker found. Nothing changes until
/// <see cref="ApplyCommand"/> runs, and then only through the change review.
/// </summary>
public sealed partial class XamlExtractViewModel(Func<XamlExtractViewModel, Task<string?>> submit, Func<SourceLocation, Task> goTo) : ObservableObject
{
    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>Asks the view to focus the name box; the view clears it once done.</summary>
    [ObservableProperty]
    public partial bool FocusFirst { get; set; }

    /// <summary>Why the worker refused the last attempt. The form stays open so the choice can be changed.</summary>
    [ObservableProperty]
    public partial string Error { get; set; } = "";

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<XamlExtractFolder> Folders { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Namespace))]
    public partial XamlExtractFolder? Folder { get; set; }

    [ObservableProperty]
    public partial bool CopyResources { get; set; } = true;

    [ObservableProperty]
    public partial IReadOnlyList<string> Changes { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<XamlExtractProblemRow> Problems { get; private set; } = [];

    public EditorViewModel? Editor { get; private set; }
    public XamlExtractRequest? Request { get; private set; }
    public XamlExtractPlan? Plan { get; private set; }

    public string Title => Plan is { Element.Length: > 0 } plan ? $"Extract <{plan.Element}> to a UserControl" : "Extract to a UserControl";
    /// <summary>The namespace the chosen folder gives, shown read-only.</summary>
    public string Namespace => Folder?.Namespace ?? "";
    /// <summary>Whether the element uses this view's resources, which is when the copy check box applies.</summary>
    public bool HasResources => Plan?.Resources is { Count: > 0 };

    public string CopyResourcesLabel => Plan?.Resources is { Count: > 0 } keys
        ? $"Copy the resources it uses from this view ({string.Join(", ", keys.Take(4))}{(keys.Count > 4 ? ", …" : "")})" : "";

    /// <summary>What is wrong with the name as typed, checked with the worker's own rule; null when it can be used.</summary>
    public string? NameProblem => IsOpen ? XamlExtractNames.Problem(Name.Trim(), Folder) : null;
    public bool Stops => Problems.Any(problem => problem.Stops);
    public bool HasProblems => Problems.Count > 0;
    public bool CanApply => IsOpen && !IsBusy && !Stops && NameProblem is null;

    /// <summary>Shows the form for the worker's plan, with the suggested name and the view's own folder chosen.</summary>
    public void Open(EditorViewModel editor, XamlExtractRequest request, XamlExtractPlan plan)
    {
        Editor = editor;
        Request = request;
        Plan = plan;
        Error = "";
        Folders = plan.Folders ?? [];
        Folder = Folders.FirstOrDefault();
        Name = plan.SuggestedName;
        CopyResources = true;
        IsBusy = false;
        IsOpen = true;
        FocusFirst = true;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(HasResources));
        OnPropertyChanged(nameof(CopyResourcesLabel));
        Refresh();
    }

    /// <summary>Closes the form once the worker has computed the change, before the change review opens.</summary>
    public void Close() => IsOpen = false;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (!CanApply) return;
        IsBusy = true;
        Error = "";
        try
        {
            if (await submit(this) is { } error) Error = error;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => IsOpen = false;

    /// <summary>Goes to a problem's place; the form closes so the place can be seen and fixed.</summary>
    [RelayCommand]
    private Task GoToAsync(SourceLocation? location)
    {
        if (location is null) return Task.CompletedTask;
        IsOpen = false;
        return goTo(location);
    }

    partial void OnNameChanged(string value)
    {
        Error = "";
        Refresh();
    }

    partial void OnFolderChanged(XamlExtractFolder? value)
    {
        Error = "";
        Refresh();
    }

    partial void OnCopyResourcesChanged(bool value) => Refresh();
    partial void OnIsBusyChanged(bool value) => Refresh();
    partial void OnIsOpenChanged(bool value) => Refresh();

    private void Refresh()
    {
        Changes = Describe();
        var copy = CopyResources && HasResources;
        Problems = Plan?.Problems?.Select(problem => new XamlExtractProblemRow(!copy && problem.MessageWithoutCopy is { } other ? other : problem.Message, problem.Stops,
            [.. problem.Places.Select(place => new XamlExtractPlaceRow(place, GoToCommand))])).OrderByDescending(row => row.Stops).ToArray() ?? [];
        OnPropertyChanged(nameof(Stops));
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(NameProblem));
        OnPropertyChanged(nameof(CanApply));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The files to be created and the edit to this view, in words.</summary>
    private string[] Describe()
    {
        if (Plan is not { } plan || Folder is not { } folder || Request is null) return [];
        var name = Name.Trim() is { Length: > 0 } typed ? typed : "…";
        var place = folder.Label.EndsWith("(project folder)", StringComparison.Ordinal) ? "the project folder" : folder.Label;
        var view = Path.GetFileName(Request.Document.Path);
        var lines = new List<string>
        {
            $"Create {name}.xaml in {place}: a UserControl in {folder.Namespace} that holds the <{plan.Element}>.",
            $"Create {name}.xaml.cs beside it, with the constructor that loads it.",
            $"In {view}, replace the <{plan.Element}> at line {plan.Line} with <{folder.Prefix}:{name} />, which keeps the attributes that place it in its parent."
        };
        if (folder.AddsPrefix) lines.Add($"Declare xmlns:{folder.Prefix} for {folder.Namespace} on the root of {view}.");
        if (HasResources && CopyResources) lines.Add(plan.Resources!.Count == 1
            ? $"Copy the resource {plan.Resources[0]} into the new control."
            : $"Copy {plan.Resources!.Count} resources into the new control: {string.Join(", ", plan.Resources)}.");
        if (plan.ProjectFile is { } project) lines.Add($"List the new files in {project}, which lists its files.");
        return [.. lines];
    }
}
