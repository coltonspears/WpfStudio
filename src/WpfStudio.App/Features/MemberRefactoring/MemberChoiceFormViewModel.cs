using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.MemberRefactoring;

/// <summary>A member the refactoring can take, ticked or not.</summary>
public sealed partial class MemberChoiceRow(MemberChoice choice, Action changed) : ObservableObject
{
    public MemberChoice Choice => choice;
    public string Name => choice.Name;
    public string Display => choice.Display;
    public string Kind => choice.Kind;
    /// <summary>The glyph of the member's kind, as completion and the outline show it.</summary>
    public string Glyph => choice.Kind switch { "Field" => "SymbolField", "Method" => "SymbolMethod", "Event" => "SymbolEvent", _ => "SymbolProperty" };

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = choice.IsChecked;

    /// <summary>Asks the view to focus this row's check box; the view clears it once done.</summary>
    [ObservableProperty]
    public partial bool FocusRequested { get; set; }

    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>An option toggle of the refactoring.</summary>
public sealed partial class MemberOptionRow(MemberOption option) : ObservableObject
{
    public string Id => option.Id;
    public string Label => option.Label;
    public string? ToolTip => option.ToolTip;

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = option.IsChecked;
}

/// <summary>
/// The choices a member refactoring needs before the worker computes it: which refactoring of those that apply at the caret, the
/// members it takes, its toggles, the interface's name or the type to pull up to. Nothing changes until <see cref="ApplyCommand"/>
/// runs, and then only through the change review.
/// </summary>
public sealed partial class MemberChoiceFormViewModel(Func<MemberChoiceFormViewModel, Task<string?>> submit) : ObservableObject
{
    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>Why the worker refused the last attempt. The form stays open so the choice can be changed.</summary>
    [ObservableProperty]
    public partial string Error { get; set; } = "";

    /// <summary>Asks the view to focus the name box; the view clears it once done.</summary>
    [ObservableProperty]
    public partial bool FocusName { get; set; }

    public EditorViewModel? Editor { get; private set; }
    public string Path { get; private set; } = "";
    public int Position { get; private set; }
    public long Version { get; private set; }

    /// <summary>Every member refactoring that applies at the caret; the form can switch between them.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<MemberRefactoringOffer> Offers { get; private set; } = [];

    [ObservableProperty]
    public partial MemberRefactoringOffer? Offer { get; set; }

    public ObservableCollection<MemberChoiceRow> Members { get; } = [];
    public ObservableCollection<MemberOptionRow> Options { get; } = [];

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<MemberDestination> Destinations { get; private set; } = [];

    [ObservableProperty]
    public partial MemberDestination? Destination { get; set; }

    public string Title => Offer is { } offer ? offer.Title.TrimEnd('…') + " · " + offer.TypeName : "";
    public string? Note => Offer?.Note;
    public bool HasChoiceOfRefactoring => Offers.Count > 1;
    public bool HasName => Offer?.SuggestedName is not null;
    public bool HasDestinations => Destinations.Count > 0;
    public bool HasOptions => Options.Count > 0;
    public int CheckedCount => Members.Count(member => member.IsChecked);
    public string Summary => $"{CheckedCount} of {Members.Count} chosen";

    /// <summary>What is wrong with the interface name as typed; null when the worker can be asked. It checks keywords and clashes itself.</summary>
    public string? NameProblem => !HasName ? null
        : Name.Trim() is not { Length: > 0 } name ? "Type a name for the interface."
        : !IsIdentifier(name) ? "Use letters, digits and underscores, starting with a letter or an underscore."
        : null;

    public bool CanApply => IsOpen && !IsBusy && CheckedCount > 0 && NameProblem is null && (!HasDestinations || Destination is not null);

    /// <summary>Shows the form for <paramref name="offers"/> at a caret of <paramref name="editor"/>, with <paramref name="kind"/> chosen.</summary>
    public void Open(EditorViewModel? editor, string path, int position, long version, IReadOnlyList<MemberRefactoringOffer> offers, string? kind)
    {
        Editor = editor;
        Path = path;
        Position = position;
        Version = version;
        Error = "";
        Offers = offers;
        var chosen = offers.FirstOrDefault(offer => offer.Kind == kind) ?? offers.FirstOrDefault();
        if (ReferenceEquals(chosen, Offer)) Load(chosen); else Offer = chosen;
        IsBusy = false;
        IsOpen = true;
        if (HasName) FocusName = true;
        else if (Members.FirstOrDefault() is { } first) first.FocusRequested = true;
        Refresh();
    }

    partial void OnOfferChanged(MemberRefactoringOffer? value) => Load(value);

    private void Load(MemberRefactoringOffer? offer)
    {
        Error = "";
        Members.Clear();
        Options.Clear();
        foreach (var member in offer?.Members ?? []) Members.Add(new(member, Refresh));
        foreach (var option in offer?.Options ?? []) Options.Add(new(option));
        Name = offer?.SuggestedName ?? "";
        Destinations = offer?.Destinations ?? [];
        Destination = Destinations.FirstOrDefault();
        Refresh();
    }

    /// <summary>The choices as the worker reads them.</summary>
    public ApplyMemberRefactoringRequest Request() => new(Path, Position, Version, Offer?.Kind ?? "",
        [.. Members.Where(member => member.IsChecked).Select(member => member.Choice.Id)],
        [.. Options.Where(option => option.IsChecked).Select(option => option.Id)],
        HasName ? Name.Trim() : null, HasDestinations ? Destination?.Id : null);

    /// <summary>Closes the form once the worker has computed the edit, before the change review opens.</summary>
    public void Close() => IsOpen = false;

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var member in Members) member.IsChecked = true;
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var member in Members) member.IsChecked = false;
    }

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

    partial void OnNameChanged(string value)
    {
        Error = "";
        Refresh();
    }

    partial void OnDestinationChanged(MemberDestination? value)
    {
        Error = "";
        Refresh();
    }

    partial void OnIsBusyChanged(bool value) => Refresh();
    partial void OnIsOpenChanged(bool value) => Refresh();
    partial void OnOffersChanged(IReadOnlyList<MemberRefactoringOffer> value) => Refresh();
    partial void OnDestinationsChanged(IReadOnlyList<MemberDestination> value) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(HasChoiceOfRefactoring));
        OnPropertyChanged(nameof(HasName));
        OnPropertyChanged(nameof(HasDestinations));
        OnPropertyChanged(nameof(HasOptions));
        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(NameProblem));
        OnPropertyChanged(nameof(CanApply));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private static bool IsIdentifier(string name) =>
        (char.IsLetter(name[0]) || name[0] == '_') && name.All(character => char.IsLetterOrDigit(character) || character == '_');
}
