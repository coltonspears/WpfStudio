using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Xaml.TemplateCopy;

namespace WpfStudio.App.Features.TemplateCopy;

/// <summary>
/// A place the copy can go, with the keys its dictionary already holds. <paramref name="File"/> is the other file's text for
/// <see cref="TemplateCopyDestinationKind.File"/>; <paramref name="Warning"/> says why a StaticResource may not find it there.
/// </summary>
public sealed record TemplateCopyDestination(TemplateCopyDestinationKind Kind, string Label, IReadOnlyList<string> Keys, TemplateCopyDocument? File = null, string? Warning = null)
{
    public override string ToString() => Label;
}

/// <summary>
/// The choices "Edit a copy of the template/style" asks for: the theme, the key, whether a style applies to every control of the
/// type, and where the copy goes. Nothing changes until <see cref="ApplyCommand"/> runs, and then only through the change review.
/// </summary>
public sealed partial class TemplateCopyViewModel(Func<TemplateCopyViewModel, Task<string?>> submit) : ObservableObject
{
    private string _suggested = "";

    public static IReadOnlyList<TemplateCopyTheme> Themes => TemplateCopyThemes.All;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>Why the last attempt failed. The overlay stays open so the choice can be changed.</summary>
    [ObservableProperty]
    public partial string Error { get; set; } = "";

    [ObservableProperty]
    public partial TemplateCopyTheme Theme { get; set; } = TemplateCopyThemes.Default;

    [ObservableProperty]
    public partial IReadOnlyList<TemplateCopyDestination> Destinations { get; private set; } = [];

    [ObservableProperty]
    public partial TemplateCopyDestination? Destination { get; set; }

    [ObservableProperty]
    public partial string Key { get; set; } = "";

    /// <summary>For a style: no key, so it applies to every control of the type below its dictionary.</summary>
    [ObservableProperty]
    public partial bool IsImplicit { get; set; }

    public TemplateCopyKind Kind { get; private set; }
    public EditorViewModel? Editor { get; private set; }
    public TemplateCopyDocument? Source { get; private set; }
    public TemplateCopyElement? Element { get; private set; }
    public Type? ControlType { get; private set; }

    public bool IsStyle => Kind == TemplateCopyKind.Style;
    public string TypeName => Element?.LocalName ?? "";
    public string Subtitle => Element is null ? "" : $"From the {Theme.Name} theme, for the <{Element.QualifiedName}> at the caret";
    /// <summary>A style for every control of a type needs a dictionary above the controls, not the element's own.</summary>
    public bool CanBeImplicit => IsStyle && Destination is { Kind: not TemplateCopyDestinationKind.Element };
    public bool UsesImplicit => IsImplicit && CanBeImplicit;
    public bool HasKey => !UsesImplicit;

    public string? KeyProblem => Destination is not { } destination ? "Choose where the copy goes."
        : TemplateCopyKeys.Problem(Key, UsesImplicit, TypeName, destination.Keys, destination.Label);

    /// <summary>What the change does besides adding the resource: values it replaces, why a reference is dynamic, a dictionary not merged.</summary>
    public string Notes
    {
        get
        {
            if (Element is not { } element || Destination is not { } destination) return "";
            var notes = new List<string>();
            string property = IsStyle ? "Style" : "Template";
            string? existing = IsStyle ? element.Style : element.Template;
            bool propertyElement = IsStyle ? element.HasStyleElement : element.HasTemplateElement;
            if (UsesImplicit)
            {
                if (existing is not null || propertyElement) notes.Add($"This element sets its own Style, so the new style does not apply to it.");
            }
            else
            {
                if (existing is not null) notes.Add($"Replaces {property}=\"{existing}\" on this element.");
                if (propertyElement) notes.Add($"Replaces the <{element.QualifiedName}.{property}> element.");
                if (TemplateCopyPlanner.UsesDynamicReference(element, destination.Kind))
                    notes.Add("An element cannot use its own resources through StaticResource, so the reference is a DynamicResource.");
            }
            if (destination.Warning is { } warning) notes.Add(warning);
            return string.Join(Environment.NewLine, notes);
        }
    }

    public bool HasNotes => Notes.Length > 0;

    public bool CanApply => IsOpen && !IsBusy && KeyProblem is null;
    /// <summary>The choices are locked while the copy is read, so what is reviewed is what was asked for.</summary>
    public bool CanChoose => !IsBusy;

    /// <summary>Shows the overlay for <paramref name="element"/> in <paramref name="source"/>, its key suggested for the first destination.</summary>
    public void Open(EditorViewModel? editor, TemplateCopyDocument source, TemplateCopyElement element, Type controlType, TemplateCopyKind kind, IReadOnlyList<TemplateCopyDestination> destinations)
    {
        Editor = editor;
        Source = source;
        Element = element;
        ControlType = controlType;
        Kind = kind;
        Title = kind == TemplateCopyKind.Style ? $"Edit a copy of the {element.LocalName} style" : $"Edit a copy of the {element.LocalName} template";
        Error = "";
        IsImplicit = false;
        Theme = TemplateCopyThemes.Default;
        Destinations = destinations;
        // The file's resources first: it is what a copy is for most often, and a StaticResource reaches it.
        Destination = destinations.FirstOrDefault(destination => destination.Kind == TemplateCopyDestinationKind.Root) ?? destinations.FirstOrDefault();
        Key = _suggested = TemplateCopyKeys.Suggest(element.LocalName, kind, Destination?.Keys ?? []);
        IsBusy = false;
        IsOpen = true;
        Refresh();
    }

    /// <summary>Closes the overlay once the edit is computed, before the change review opens.</summary>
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
    private void Cancel()
    {
        if (!IsBusy) IsOpen = false;
    }

    partial void OnKeyChanged(string value)
    {
        Error = "";
        Refresh();
    }

    partial void OnIsImplicitChanged(bool value)
    {
        Error = "";
        Refresh();
    }

    partial void OnThemeChanged(TemplateCopyTheme value)
    {
        Error = "";
        Refresh();
    }

    partial void OnDestinationChanged(TemplateCopyDestination? value)
    {
        Error = "";
        // A key the user has not changed follows the destination, so it stays free there.
        if (Key == _suggested && Element is { } element) Key = _suggested = TemplateCopyKeys.Suggest(element.LocalName, Kind, value?.Keys ?? []);
        Refresh();
    }

    partial void OnIsBusyChanged(bool value) => Refresh();
    partial void OnIsOpenChanged(bool value) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsStyle));
        OnPropertyChanged(nameof(TypeName));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(CanBeImplicit));
        OnPropertyChanged(nameof(UsesImplicit));
        OnPropertyChanged(nameof(HasKey));
        OnPropertyChanged(nameof(KeyProblem));
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanChoose));
        ApplyCommand.NotifyCanExecuteChanged();
    }
}
