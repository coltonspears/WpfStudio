using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.ChoiceInputs;
using WpfStudio.Workspace.Xaml;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.App.Features.XamlRefactoring;

/// <summary>An attribute that extract to style can move into the style; ticked when it is likely shared.</summary>
public sealed partial class XamlStyleSetterRow(XamlStyleSetterChoice choice, Action changed) : ObservableObject
{
    public string Property => choice.Property;
    public string Value => choice.Value;
    /// <summary>Why the attribute starts unticked, such as "Layout of this element".</summary>
    public string? Reason => choice.Reason;
    /// <summary>The attribute as the sibling lists write it, to count the siblings the style would also fit.</summary>
    public string Pair => Property + "=" + Value;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = choice.Selected;

    partial void OnIsSelectedChanged(bool value) => changed();
}

/// <summary>
/// The choices a XAML refactoring needs before the worker computes it: the key and dictionary of a new resource, the
/// attributes of a new style, the container to wrap in, or a binding's options. Nothing changes until
/// <see cref="ApplyCommand"/> runs, and then only through the change review.
/// </summary>
public sealed partial class XamlRefactoringFormViewModel(Func<XamlRefactoringFormViewModel, Task<string?>> submit) : ObservableObject
{
    /// <summary>"Default" leaves the option out of the binding.</summary>
    public static IReadOnlyList<string> Modes { get; } = ["Default", "OneWay", "TwoWay", "OneTime", "OneWayToSource"];
    public static IReadOnlyList<string> UpdateSourceTriggers { get; } = ["Default", "PropertyChanged", "LostFocus", "Explicit"];

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Kind { get; private set; } = "";

    /// <summary>Asks the view to focus the first box; the view clears it once done.</summary>
    [ObservableProperty]
    public partial bool FocusFirst { get; set; }

    /// <summary>Why the worker refused the last attempt. The form stays open so the choice can be changed.</summary>
    [ObservableProperty]
    public partial string Error { get; set; } = "";

    public EditorViewModel? Editor { get; private set; }
    public XamlRefactoringRequest? Request { get; private set; }
    public XamlRefactoringOffer? Offer { get; private set; }

    public bool IsResource => Kind == Kinds.ExtractResource;
    public bool IsStyle => Kind == Kinds.ExtractStyle;
    public bool IsWrap => Kind == Kinds.Wrap;
    public bool IsBinding => Kind == Kinds.BindingOptions;
    public bool HasKey => IsResource || IsStyle;

    // ------------------------------------------------------------------ Key and dictionary

    [ObservableProperty]
    public partial string Key { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<XamlResourceTarget> Targets { get; private set; } = [];

    [ObservableProperty]
    public partial XamlResourceTarget? Target { get; set; }

    [ObservableProperty]
    public partial bool IsDynamic { get; set; }

    [ObservableProperty]
    public partial bool ReplaceAll { get; set; }

    /// <summary>Why a StaticResource cannot reach the chosen dictionary from here, which leaves DynamicResource as the only choice.</summary>
    public string? DynamicOnlyReason => Target?.DynamicOnlyReason;
    public bool CanChooseStatic => DynamicOnlyReason is null;
    public int OtherUses => IsResource ? Target?.OtherUses ?? 0 : 0;
    public bool HasOtherUses => OtherUses > 0;
    public string ReplaceAllLabel => OtherUses == 1 ? "Also replace 1 identical value" : $"Also replace {OtherUses} identical values";

    /// <summary>What is wrong with the key as typed, checked with the worker's own rule; null when it can be used.</summary>
    public string? KeyProblem => !HasKey || IsStyle && IsImplicit ? null
        : Target is null ? "Choose where it goes."
        : XamlResourceKeys.Problem(Key, Target.Label, Target.Keys);

    // ------------------------------------------------------------------ Style

    public ObservableCollection<XamlStyleSetterRow> Setters { get; } = [];

    /// <summary>An implicit style has no key and applies to every element of its type below the dictionary.</summary>
    [ObservableProperty]
    public partial bool IsImplicit { get; set; }

    [ObservableProperty]
    public partial bool ApplyToSiblings { get; set; }

    public string TargetType => Offer?.Form?.TargetType ?? "";
    public string? BasedOn => Offer?.Form?.BasedOn;
    public string BasedOnNote => BasedOn is { } style ? "The element's own Style becomes the new style's BasedOn: " + style : "";
    public int MatchingSiblings => IsStyle ? XamlStyleSiblings.Count(Offer?.Form?.Siblings, [.. Setters.Where(setter => setter.IsSelected).Select(setter => setter.Pair)], BasedOn) : 0;
    public bool HasMatchingSiblings => MatchingSiblings > 0;

    public string SiblingsLabel => MatchingSiblings == 1
        ? "Also use it on 1 sibling with the same values"
        : $"Also use it on {MatchingSiblings} siblings with the same values";

    // ------------------------------------------------------------------ Wrap

    [ObservableProperty]
    public partial IReadOnlyList<string> Containers { get; private set; } = [];

    /// <summary>The container element. The list holds the usual ones; any other element, with its prefix, can be typed.</summary>
    [ObservableProperty]
    public partial string Container { get; set; } = "";

    /// <summary>Why the typed container is not an element name (a space, angle brackets, a property such as Grid.Row); said while it is typed.</summary>
    public string? ContainerProblem => IsWrap ? ChoiceInputXaml.ContainerProblem(Container) : null;

    // ------------------------------------------------------------------ Binding

    [ObservableProperty]
    public partial string Mode { get; set; } = "Default";

    [ObservableProperty]
    public partial string UpdateSourceTrigger { get; set; } = "Default";

    /// <summary>Empty leaves FallbackValue out.</summary>
    [ObservableProperty]
    public partial string FallbackValue { get; set; } = "";

    /// <summary>Whether <paramref name="offer"/> asks for choices first; the others are computed and reviewed at once.</summary>
    public static bool NeedsForm(XamlRefactoringOffer offer) =>
        offer.Form is not null && offer.Kind is Kinds.ExtractResource or Kinds.ExtractStyle or Kinds.Wrap or Kinds.BindingOptions;

    public bool CanApply => IsOpen && !IsBusy && KeyProblem is null
        && (!IsStyle || Setters.Any(setter => setter.IsSelected))
        && (!IsWrap || Container.Trim().Length > 0 && ContainerProblem is null);

    /// <summary>Shows the form for <paramref name="offer"/>, filled with what the worker suggested.</summary>
    public void Open(EditorViewModel editor, XamlRefactoringRequest request, XamlRefactoringOffer offer)
    {
        var form = offer.Form ?? new XamlRefactoringForm();
        Editor = editor;
        Request = request;
        Offer = offer;
        Kind = offer.Kind;
        Title = offer.Title.TrimEnd('…');
        Error = "";
        Targets = form.Targets ?? [];
        Target = Targets.FirstOrDefault(target => target.Id == "root") ?? Targets.FirstOrDefault();
        Key = form.SuggestedKey ?? "";
        IsDynamic = !CanChooseStatic;
        ReplaceAll = false;
        IsImplicit = false;
        ApplyToSiblings = false;
        Setters.Clear();
        foreach (var setter in form.Setters ?? []) Setters.Add(new(setter, Refresh));
        Containers = form.Choices ?? [];
        Container = Containers.FirstOrDefault() ?? "";
        Mode = form.Mode is { Length: > 0 } mode ? mode : "Default";
        UpdateSourceTrigger = form.UpdateSourceTrigger is { Length: > 0 } trigger ? trigger : "Default";
        FallbackValue = form.FallbackValue ?? "";
        IsBusy = false;
        IsOpen = true;
        FocusFirst = true;
        Refresh();
    }

    /// <summary>The choices as the worker reads them.</summary>
    public XamlRefactoringChoices Choices() => Kind switch
    {
        Kinds.ExtractResource => new(Key: Key.Trim(), Target: Target?.Id, Dynamic: IsDynamic || !CanChooseStatic, ReplaceAll: ReplaceAll && HasOtherUses),
        Kinds.ExtractStyle => new(Key: IsImplicit ? "" : Key.Trim(), Target: Target?.Id,
            Properties: [.. Setters.Where(setter => setter.IsSelected).Select(setter => setter.Property)], ApplyToSiblings: ApplyToSiblings && HasMatchingSiblings),
        Kinds.Wrap => new(Container: Container.Trim()),
        Kinds.BindingOptions => new(Mode: Mode, UpdateSourceTrigger: UpdateSourceTrigger, FallbackValue: FallbackValue),
        _ => new()
    };

    /// <summary>Closes the form once the worker has computed the edit, before the change review opens.</summary>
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

    partial void OnKeyChanged(string value)
    {
        Error = "";
        Refresh();
    }

    partial void OnTargetChanged(XamlResourceTarget? value)
    {
        Error = "";
        if (value?.DynamicOnlyReason is not null) IsDynamic = true;
        Refresh();
    }

    partial void OnIsImplicitChanged(bool value) => Refresh();

    partial void OnContainerChanged(string value)
    {
        Error = "";
        Refresh();
    }

    partial void OnIsBusyChanged(bool value) => Refresh();
    partial void OnIsOpenChanged(bool value) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsResource));
        OnPropertyChanged(nameof(IsStyle));
        OnPropertyChanged(nameof(IsWrap));
        OnPropertyChanged(nameof(IsBinding));
        OnPropertyChanged(nameof(HasKey));
        OnPropertyChanged(nameof(DynamicOnlyReason));
        OnPropertyChanged(nameof(CanChooseStatic));
        OnPropertyChanged(nameof(OtherUses));
        OnPropertyChanged(nameof(HasOtherUses));
        OnPropertyChanged(nameof(ReplaceAllLabel));
        OnPropertyChanged(nameof(KeyProblem));
        OnPropertyChanged(nameof(ContainerProblem));
        OnPropertyChanged(nameof(TargetType));
        OnPropertyChanged(nameof(BasedOn));
        OnPropertyChanged(nameof(BasedOnNote));
        OnPropertyChanged(nameof(MatchingSiblings));
        OnPropertyChanged(nameof(HasMatchingSiblings));
        OnPropertyChanged(nameof(SiblingsLabel));
        if (!HasMatchingSiblings && ApplyToSiblings) ApplyToSiblings = false;
        OnPropertyChanged(nameof(CanApply));
        ApplyCommand.NotifyCanExecuteChanged();
    }
}
