using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Wpf;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.App.Features.Workbench;

/// <summary>A form Solution Explorer shows over the window while it asks for a name, references or a new project.</summary>
public abstract partial class ExplorerForm(string title, string intro, Func<Task> accept, Action cancel) : ObservableObject
{
    public string Title { get; } = title;
    public string Intro { get; } = intro;
    /// <summary>Why the form cannot be accepted yet, shown under it; empty when it can.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem)), NotifyCanExecuteChangedFor(nameof(AcceptCommand))] public partial string Problem { get; protected set; } = "";
    public bool HasProblem => Problem.Length > 0;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(AcceptCommand))] public partial bool IsWorking { get; set; }
    protected virtual bool CanAccept() => !HasProblem && !IsWorking;
    [RelayCommand(CanExecute = nameof(CanAccept))] private async Task AcceptAsync()
    {
        IsWorking = true;
        try { await accept(); }
        finally { IsWorking = false; }
    }
    [RelayCommand] private void Cancel() => cancel();
    protected void Recheck() => Problem = Validate() ?? "";
    protected abstract string? Validate();
}

/// <summary>A kind the Add form creates: a C# type, a folder, or a file of any kind.</summary>
public sealed record ExplorerItemKind(string Label, string Detail, string Icon, CodeItemKind? Code = null, bool IsFolder = false)
{
    public bool IsCode => Code is not null;

    /// <summary>
    /// The template of an extension that makes it, or null for WpfStudio's own kinds.
    /// </summary>
    public ExtensionTemplate? Template { get; init; }

    public override string ToString() => Label;

    public static IReadOnlyList<ExplorerItemKind> All { get; } =
    [
        new("Class", "A C# class in its own file", "CSharp", CodeItemKind.Class),
        new("Interface", "A C# interface", "CSharp", CodeItemKind.Interface),
        new("Record", "A positional C# record", "CSharp", CodeItemKind.Record),
        new("Enum", "A C# enumeration", "CSharp", CodeItemKind.Enum),
        new("Struct", "A C# struct", "CSharp", CodeItemKind.Struct),
        new("Folder", "An empty folder", "Folder", IsFolder: true),
        new("File", "An empty file; type its name with the extension", "File"),
    ];
}

/// <summary>
/// The name box of Add and Rename. The name is checked as it is typed, against the rules of what is being named and
/// against what is in the folder already; the reason is shown and the button stays off until the name will do.
/// </summary>
public sealed partial class ExplorerNameForm : ExplorerForm
{
    private readonly Func<ExplorerItemKind?, string, string?> _validate;

    public ExplorerNameForm(string title, string intro, string acceptLabel, IReadOnlyList<ExplorerItemKind> kinds, ExplorerItemKind? kind, string name,
        Func<ExplorerItemKind?, string, string?> validate, Func<Task> accept, Action cancel) : base(title, intro, accept, cancel)
    {
        AcceptLabel = acceptLabel; Kinds = kinds; _validate = validate;
        SelectedKind = kind; Name = name;
        Recheck();
    }

    public string AcceptLabel { get; }
    public IReadOnlyList<ExplorerItemKind> Kinds { get; }
    public bool ShowKinds => Kinds.Count > 1;
    [ObservableProperty] public partial ExplorerItemKind? SelectedKind { get; set; }
    [ObservableProperty] public partial string Name { get; set; } = "";
    /// <summary>Offered when a renamed file declares a type of the same name: rename the type and its uses as well.</summary>
    [ObservableProperty] public partial bool OfferTypeRename { get; set; }
    [ObservableProperty] public partial bool RenameType { get; set; } = true;
    [ObservableProperty] public partial string TypeRenameLabel { get; set; } = "";

    /// <summary>
    /// The name to begin with when the user chooses a kind that comes from a template.
    /// </summary>
    public Func<ExtensionTemplate, string>? SuggestName { get; init; }

    partial void OnSelectedKindChanged(ExplorerItemKind? value)
    {
        if (value?.Template is { } template && SuggestName?.Invoke(template) is { Length: > 0 } name)
        {
            Name = name;
        }

        Recheck();
    }

    partial void OnNameChanged(string value) => Recheck();
    protected override string? Validate() => _validate is null ? null : _validate(SelectedKind, Name);
}

/// <summary>A project the reference form offers, ticked when it is referenced, and off with the reason when referencing it would close a circle.</summary>
public sealed partial class ProjectReferenceChoice(string name, string path, bool isReferenced, string? blockedReason) : ObservableObject
{
    public string Name { get; } = name;
    public string Path { get; } = path;
    public bool WasReferenced { get; } = isReferenced;
    [ObservableProperty] public partial bool IsChecked { get; set; } = isReferenced;
    public bool IsEnabled => Reason.Length == 0 || WasReferenced;
    public string Reason { get; } = blockedReason ?? "";
    public bool HasReason => Reason.Length > 0 && !WasReferenced;
}

/// <summary>The checklist of the solution's other projects that Add project reference shows.</summary>
public sealed class ProjectReferenceForm(string title, string intro, IReadOnlyList<ProjectReferenceChoice> choices, Func<Task> accept, Action cancel)
    : ExplorerForm(title, intro, accept, cancel)
{
    public ObservableCollection<ProjectReferenceChoice> Choices { get; } = [.. choices];
    public bool HasChoices => Choices.Count > 0;
    protected override string? Validate() => null;
}

/// <summary>Add › New project: the template, the name, where it goes and the framework, each from a list where the valid values are known.</summary>
public sealed partial class NewProjectForm : ExplorerForm
{
    private readonly Func<string, string, string?> _validate;
    private readonly Func<string?, Task<string?>> _browse;

    public NewProjectForm(string title, string intro, IReadOnlyList<ProjectTemplate> templates, IReadOnlyList<string> frameworks, string location,
        Func<string, string, string?> validate, Func<string?, Task<string?>> browse, Func<Task> accept, Action cancel) : base(title, intro, accept, cancel)
    {
        _validate = validate; _browse = browse;
        Templates = templates; Frameworks = ["Template default", .. frameworks];
        SelectedTemplate = templates.FirstOrDefault(); SelectedFramework = Frameworks.Count > 1 ? Frameworks[1] : Frameworks[0];
        Location = location; Name = "";
        Recheck();
    }

    public IReadOnlyList<ProjectTemplate> Templates { get; }
    public IReadOnlyList<string> Frameworks { get; }
    [ObservableProperty] public partial ProjectTemplate? SelectedTemplate { get; set; }
    [ObservableProperty] public partial string SelectedFramework { get; set; } = "";
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Location { get; set; } = "";
    /// <summary>The framework to pass to <c>dotnet new</c>; null leaves it to the template.</summary>
    public string? Framework => SelectedFramework.StartsWith("net", StringComparison.Ordinal) ? SelectedFramework : null;
    partial void OnNameChanged(string value) => Recheck();
    partial void OnLocationChanged(string value) => Recheck();
    partial void OnSelectedTemplateChanged(ProjectTemplate? value) => Recheck();
    [RelayCommand] private async Task BrowseAsync() { if (await _browse(Location) is { Length: > 0 } folder) Location = folder; }
    protected override string? Validate() => SelectedTemplate is null ? "Choose a template." : _validate is null ? null : _validate(Name, Location);
}
