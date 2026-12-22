using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Refactoring;

namespace WpfStudio.App.Features.Refactoring;

/// <summary>One parameter in the change signature form: an existing one, which can move, be renamed or removed, or a new one.</summary>
public sealed partial class SignatureParameterRow : ObservableObject
{
    private readonly ChangeSignatureFormViewModel _form;

    public SignatureParameterRow(ChangeSignatureFormViewModel form, int? original, string name, string type, string modifiers, string? defaultValue,
        string? callSiteValue = null, bool named = false)
    {
        _form = form;
        Original = original;
        OriginalName = name;
        Type = type;
        Modifiers = modifiers;
        DefaultValue = defaultValue;
        CallSiteValue = callSiteValue;
        Named = named;
        Name = name;
    }

    /// <summary>The parameter's index in the declaration; null for a parameter the form adds.</summary>
    public int? Original { get; }
    public string OriginalName { get; }
    public string Type { get; }
    public string Modifiers { get; }
    public string? DefaultValue { get; }
    public string? CallSiteValue { get; }
    public bool Named { get; }
    public bool IsNew => Original is null;
    public bool IsThis => Modifiers.Split(' ').Contains("this");
    public bool IsParams => Modifiers.Split(' ').Contains("params");
    public bool IsOptional => !string.IsNullOrWhiteSpace(DefaultValue);

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial bool IsRemoved { get; set; }

    /// <summary>The parameter as the new declaration writes it.</summary>
    public string Display => SignatureText.Parameter(Modifiers, Type, Name, DefaultValue);
    public string? NameProblem => IsRemoved ? null : SignatureText.NameProblem(Name);
    public string RemoveLabel => IsNew ? "Remove the new parameter" : IsRemoved ? "Keep this parameter" : "Remove this parameter";

    /// <summary>What happens at the calls: for a new parameter its value, for a renamed one its old name.</summary>
    public string Note => IsNew
        ? string.IsNullOrWhiteSpace(CallSiteValue) ? "New · calls use the default" : $"New · calls pass {(Named ? Name + ": " : "")}{CallSiteValue}"
        : IsRemoved ? "Removed · calls drop its argument"
        : Name != OriginalName ? "Was " + OriginalName : "";

    partial void OnNameChanged(string value)
    {
        Changed();
    }

    partial void OnIsRemovedChanged(bool value)
    {
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Display));
        OnPropertyChanged(nameof(NameProblem));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(RemoveLabel));
        _form.Refresh();
    }

    [RelayCommand]
    private void MoveUp() => _form.Move(this, -1);

    [RelayCommand]
    private void MoveDown() => _form.Move(this, 1);

    [RelayCommand]
    private void ToggleRemove() => _form.ToggleRemove(this);
}

/// <summary>
/// The change signature form: the member's parameters to reorder, rename, remove and add to, with a live preview of the new
/// signature. Nothing changes until <see cref="ReviewCommand"/> has the worker compute the edit, and then only through the change review.
/// </summary>
public sealed partial class ChangeSignatureFormViewModel(Func<ChangeSignatureFormViewModel, Task<string?>> submit) : ObservableObject
{
    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>Why the worker refused the last attempt. The form stays open so the list can be changed.</summary>
    [ObservableProperty]
    public partial string Error { get; set; } = "";

    /// <summary>Asks the view to focus the list; the view clears it once done.</summary>
    [ObservableProperty]
    public partial bool FocusFirst { get; set; }

    [ObservableProperty]
    public partial SignatureParameterRow? SelectedRow { get; set; }

    public ObservableCollection<SignatureParameterRow> Rows { get; } = [];
    public ChangeSignatureInfo? Info { get; private set; }
    public EditorViewModel? Editor { get; private set; }
    /// <summary>The request the form was opened for, which the edit is computed against.</summary>
    public ChangeSignatureRequest? Request { get; private set; }
    /// <summary>The editor's text when the form opened; the edit applies only while the editor still shows it.</summary>
    public string Content { get; private set; } = "";
    public IReadOnlyList<string> TypeNames => Info?.TypeNames ?? [];

    public string Title => Info is null ? "Change signature" : $"Change signature: {Info.Name}";
    public string Preview => Info is null ? "" : SignatureText.Preview(Info.Prefix, Info.Open, Info.Close, Rows.Where(row => !row.IsRemoved).Select(row => row.Display));

    public string Reach => Info is null ? "" : CallsText(Info.CallSites, Info.Files) + (Info.RelatedMembers.Count == 0 ? ""
        : Info.RelatedMembers.Count == 1 ? $" · also changes {Info.RelatedMembers[0]}" : $" · also changes {Info.RelatedMembers.Count} related declarations");

    public string RelatedList => Info is null ? "" : string.Join(Environment.NewLine, Info.RelatedMembers);

    // ------------------------------------------------------------------ Add parameter

    [ObservableProperty]
    public partial string NewType { get; set; } = "";

    [ObservableProperty]
    public partial string NewName { get; set; } = "";

    /// <summary>Written in the declaration; empty makes the parameter required.</summary>
    [ObservableProperty]
    public partial string NewDefault { get; set; } = "";

    /// <summary>Written at every call; may be empty when the parameter has a default value.</summary>
    [ObservableProperty]
    public partial string NewCallSiteValue { get; set; } = "";

    [ObservableProperty]
    public partial bool NewNamed { get; set; }

    /// <summary>What is wrong with the parameter about to be added, once something has been typed; null when it can be added.</summary>
    public string? AddProblem
    {
        get
        {
            if (NewType.Length == 0 && NewName.Length == 0) return null;
            if (SignatureText.TypeProblem(NewType) is { } typeProblem) return typeProblem;
            if (SignatureText.NameProblem(NewName) is { } nameProblem) return nameProblem;
            if (Rows.Any(row => !row.IsRemoved && Bare(row.Name) == Bare(NewName.Trim()))) return $"There is already a parameter named {NewName.Trim()}.";
            if (string.IsNullOrWhiteSpace(NewCallSiteValue) && string.IsNullOrWhiteSpace(NewDefault)) return "Give the calls a value, or the parameter a default value.";
            return null;
        }
    }

    public bool CanAdd => IsOpen && NewType.Trim().Length > 0 && NewName.Trim().Length > 0 && AddProblem is null;

    // ------------------------------------------------------------------ The whole list

    /// <summary>Why the list cannot be applied as it stands, as the worker would refuse it; null when it can.</summary>
    public string? Problem
    {
        get
        {
            var kept = Rows.Where(row => !row.IsRemoved).ToArray();
            if (kept.Select(row => row.NameProblem).FirstOrDefault(problem => problem is not null) is { } nameProblem) return nameProblem;
            if (kept.GroupBy(row => Bare(row.Name)).FirstOrDefault(group => group.Count() > 1) is { } twice) return $"Two parameters are named {twice.Key}.";
            if (Rows.FirstOrDefault(row => row.IsThis) is { } self && (self.IsRemoved || kept[0] != self)) return "The 'this' parameter of an extension method stays first.";
            if (kept.Length > 0 && kept[..^1].FirstOrDefault(row => row.IsParams) is { } spread) return $"{spread.Name} is a params parameter, so it must be last.";
            var optional = false;
            foreach (var row in kept)
            {
                if (optional && !row.IsOptional && !row.IsParams) return $"{row.Name} has no default value, so it cannot follow a parameter that has one.";
                optional |= row.IsOptional;
            }
            return null;
        }
    }

    public bool HasChanges => Rows.Any(row => row.IsNew || row.IsRemoved || row.Name != row.OriginalName)
        || Rows.Where(row => !row.IsNew).Select(row => row.Original).Where((original, index) => original != index).Any();

    public bool CanReview => IsOpen && !IsBusy && HasChanges && Problem is null;

    /// <summary>Shows the form for the member <paramref name="info"/> describes.</summary>
    public void Open(EditorViewModel editor, ChangeSignatureRequest request, string content, ChangeSignatureInfo info)
    {
        Editor = editor;
        Request = request;
        Content = content;
        Info = info;
        Rows.Clear();
        for (var index = 0; index < info.Parameters.Count; index++)
        {
            var parameter = info.Parameters[index];
            Rows.Add(new(this, index, parameter.Name, parameter.Type, parameter.Modifiers, parameter.DefaultValue));
        }
        SelectedRow = Rows.FirstOrDefault();
        ClearNew();
        Error = "";
        IsBusy = false;
        IsOpen = true;
        FocusFirst = true;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Reach));
        OnPropertyChanged(nameof(RelatedList));
        OnPropertyChanged(nameof(TypeNames));
        Refresh();
    }

    /// <summary>The list as the worker reads it: kept and new parameters in their new order.</summary>
    public IReadOnlyList<ChangeSignatureParameterEdit> Edits() => [.. Rows.Where(row => !row.IsRemoved).Select(row => row.IsNew
        ? new ChangeSignatureParameterEdit(null, row.Name.Trim(), row.Type.Trim(), NullIfEmpty(row.DefaultValue), NullIfEmpty(row.CallSiteValue), row.Named)
        : new ChangeSignatureParameterEdit(row.Original, row.Name.Trim()))];

    /// <summary>Closes the form once the worker has computed the edit, before the change review opens.</summary>
    public void Close() => IsOpen = false;

    internal void Move(SignatureParameterRow row, int by)
    {
        var from = Rows.IndexOf(row);
        var to = from + by;
        if (from < 0 || to < 0 || to >= Rows.Count) return;
        Rows.Move(from, to);
        SelectedRow = row;
        Error = "";
        Refresh();
    }

    internal void ToggleRemove(SignatureParameterRow row)
    {
        if (row.IsNew)
        {
            Rows.Remove(row);
            Refresh();
            return;
        }
        row.IsRemoved = !row.IsRemoved;
        Error = "";
    }

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void AddParameter()
    {
        if (!CanAdd) return;
        // A new parameter goes before the params parameter, which must stay last, and otherwise at the end.
        var row = new SignatureParameterRow(this, null, NewName.Trim(), NewType.Trim(), "", NullIfEmpty(NewDefault), NullIfEmpty(NewCallSiteValue), NewNamed);
        var spread = Rows.ToList().FindIndex(existing => existing.IsParams && !existing.IsRemoved);
        if (spread >= 0) Rows.Insert(spread, row); else Rows.Add(row);
        SelectedRow = row;
        ClearNew();
        Error = "";
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanReview))]
    private async Task ReviewAsync()
    {
        if (!CanReview) return;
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

    [RelayCommand]
    private void MoveSelectedUp()
    {
        if (SelectedRow is { } row) Move(row, -1);
    }

    [RelayCommand]
    private void MoveSelectedDown()
    {
        if (SelectedRow is { } row) Move(row, 1);
    }

    partial void OnNewTypeChanged(string value) => RefreshAdd();
    partial void OnNewNameChanged(string value) => RefreshAdd();
    partial void OnNewDefaultChanged(string value) => RefreshAdd();
    partial void OnNewCallSiteValueChanged(string value) => RefreshAdd();
    partial void OnIsBusyChanged(bool value) => Refresh();
    partial void OnIsOpenChanged(bool value) => Refresh();

    private void ClearNew()
    {
        NewType = "";
        NewName = "";
        NewDefault = "";
        NewCallSiteValue = "";
        NewNamed = false;
    }

    private void RefreshAdd()
    {
        OnPropertyChanged(nameof(AddProblem));
        OnPropertyChanged(nameof(CanAdd));
        AddParameterCommand.NotifyCanExecuteChanged();
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(CanReview));
        ReviewCommand.NotifyCanExecuteChanged();
        RefreshAdd();
    }

    private static string CallsText(int calls, int files) => calls switch
    {
        0 => "No calls to change",
        1 => "1 call changes",
        _ => $"{calls} calls in {files} file{(files == 1 ? "" : "s")} change"
    };

    private static string Bare(string name) => name.StartsWith('@') ? name[1..] : name;
    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
