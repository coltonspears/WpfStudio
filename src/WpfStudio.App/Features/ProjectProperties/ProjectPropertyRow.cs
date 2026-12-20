using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Projects;

namespace WpfStudio.App.Features.ProjectProperties;

/// <summary>A framework in the target framework row's checklist; checking it adds it to the semicolon list.</summary>
public sealed partial class FrameworkOption(string name, ProjectPropertyRow owner) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value) => owner.FrameworkToggled(this);
}

/// <summary>
/// One row of a properties page: a label, the control that edits the value, a line that says what it does, and any note
/// or error. <see cref="Value"/> is what the project file will declare; empty means not declared, so the default applies.
/// </summary>
public sealed partial class ProjectPropertyRow : ObservableObject
{
    private readonly Func<ProjectPropertyRow, Task>? _browse;
    private readonly bool _required;
    private bool _syncingFrameworks;
    /// <summary>What a toggle reads as with no declaration in the project: the value Directory.Build.props sets, else the default.</summary>
    private readonly bool _toggleFallback;

    /// <param name="required">The project cannot build without a value, so clearing it is an error rather than a return to a default.</param>
    public ProjectPropertyRow(ProjectPropertyDescriptor descriptor, ProjectPropertyValue value, Func<ProjectPropertyRow, Task>? browse = null, bool required = false)
    {
        Descriptor = descriptor;
        _browse = browse;
        _required = required;
        Source = value.Source;
        OriginalValue = value.Value ?? "";
        _toggleFallback = bool.TryParse(value.InheritedValue?.Trim(), out var inherited) ? inherited : descriptor.ToggleDefault;
        IsReadOnly = !value.IsEditable || descriptor.DisabledReason != null;
        Note = descriptor.DisabledReason ?? value.Note ?? "";
        if (descriptor.Editor == PropertyEditor.Choice)
        {
            Choices.Add(new("", descriptor.DefaultLabel));
            foreach (var choice in descriptor.Choices ?? []) Choices.Add(choice);
        }
        else foreach (var choice in descriptor.Choices ?? []) Suggestions.Add(choice.Value);
        Value = OriginalValue;
        EnsureChoice(Value);
    }

    public ProjectPropertyDescriptor Descriptor { get; }
    public string Name => Descriptor.Name;
    public string Label => Descriptor.Label;
    public string Description => Descriptor.Description;
    public string Placeholder => Descriptor.DefaultLabel;
    public PropertySource Source { get; }
    /// <summary>The value when the page was loaded: the declared one, or for an inherited property the one Directory.Build.props sets.</summary>
    public string OriginalValue { get; }
    /// <summary>Conditioned, holding markup, or not supported (trimming in WPF): shown, not changed.</summary>
    public bool IsReadOnly { get; }
    public bool IsEditable => !IsReadOnly;
    /// <summary>Where the value comes from, when that matters, or why it cannot be changed.</summary>
    public string Note { get; }

    public bool IsChoice => Descriptor.Editor == PropertyEditor.Choice;
    public bool IsEditableChoice => Descriptor.Editor == PropertyEditor.EditableChoice;
    public bool IsText => Descriptor.Editor == PropertyEditor.Text;
    public bool IsToggle => Descriptor.Editor == PropertyEditor.Toggle;
    public bool IsPath => Descriptor.Editor is PropertyEditor.File or PropertyEditor.Folder;
    public bool HasFrameworkChecklist => FrameworkOptions.Count > 0;

    /// <summary>The fixed list of a choice row, starting with the default.</summary>
    public ObservableCollection<PropertyChoice> Choices { get; } = [];
    /// <summary>What an editable list offers; anything else valid can be typed.</summary>
    public ObservableCollection<string> Suggestions { get; } = [];
    public ObservableCollection<FrameworkOption> FrameworkOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged), nameof(IsOn), nameof(HasError))]
    public partial string Value { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; private set; } = "";

    /// <summary>False for rows that only apply to Windows target frameworks while none is chosen.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    public bool HasError => Error.Length > 0;
    public bool IsChanged => !IsReadOnly && Value.Trim() != OriginalValue;
    /// <summary>The value to write, trimmed; empty removes the declaration.</summary>
    public string NewValue => Value.Trim();

    /// <summary>Raised when the value changes, for the page to recount its changes and errors.</summary>
    public event Action<ProjectPropertyRow>? Changed;

    partial void OnValueChanged(string value)
    {
        Error = IsReadOnly ? ""
            : _required && value.Trim().Length == 0 ? "Choose a value: the project cannot build without one."
            : Descriptor.Validate?.Invoke(value.Trim()) ?? "";
        SyncFrameworks();
        Changed?.Invoke(this);
    }

    /// <summary>
    /// A toggle shows its declared value, or the inherited or default one when there is none. Turning it to what it would be
    /// without a declaration removes the declaration, unless the project declared that value itself; any other value is written,
    /// so an explicit false still beats a true from Directory.Build.props.
    /// </summary>
    public bool IsOn
    {
        get => bool.TryParse(Value.Trim(), out var on) ? on : _toggleFallback;
        set
        {
            if (value == IsOn) return;
            var text = value ? "true" : "false";
            Value = value == _toggleFallback && Source != PropertySource.Inherited && !string.Equals(OriginalValue, text, StringComparison.OrdinalIgnoreCase) ? "" : text;
        }
    }

    /// <summary>A value the list does not have, such as $(Something) or a hand-written one, stays shown and selected.</summary>
    private void EnsureChoice(string value)
    {
        if (IsChoice && value.Length > 0 && !Choices.Any(choice => string.Equals(choice.Value, value, StringComparison.Ordinal)))
            Choices.Add(new(value, value + " (as written in the project)"));
    }

    public void SetSuggestions(IEnumerable<string> values)
    {
        var current = Value;
        Suggestions.Clear();
        foreach (var value in values) Suggestions.Add(value);
        // Refilling the list of an editable combo box can clear its text; the value is kept.
        if (Value != current) Value = current;
    }

    /// <summary>Replaces a choice row's fixed list (language versions, which depend on the installed SDKs), keeping the default first.</summary>
    public void SetChoices(IEnumerable<PropertyChoice> choices)
    {
        var current = Value;
        Choices.Clear();
        Choices.Add(new("", Descriptor.DefaultLabel));
        foreach (var choice in choices) Choices.Add(choice);
        EnsureChoice(current);
        if (Value != current) Value = current;
    }

    public void SetFrameworkOptions(IEnumerable<string> frameworks)
    {
        FrameworkOptions.Clear();
        var chosen = TargetFrameworkCatalog.Split(Value);
        // A framework the project uses that the list does not offer is still shown, so unchecking it is possible.
        foreach (var framework in frameworks.Concat(chosen).Distinct(StringComparer.OrdinalIgnoreCase)) FrameworkOptions.Add(new(framework, this));
        SyncFrameworks();
        OnPropertyChanged(nameof(HasFrameworkChecklist));
    }

    internal void FrameworkToggled(FrameworkOption option)
    {
        if (_syncingFrameworks) return;
        var list = TargetFrameworkCatalog.Split(Value).ToList();
        list.RemoveAll(framework => string.Equals(framework, option.Name, StringComparison.OrdinalIgnoreCase));
        if (option.IsChecked) list.Add(option.Name);
        Value = TargetFrameworkCatalog.Join(list);
    }

    private void SyncFrameworks()
    {
        if (FrameworkOptions.Count == 0) return;
        _syncingFrameworks = true;
        try
        {
            var chosen = TargetFrameworkCatalog.Split(Value);
            foreach (var option in FrameworkOptions) option.IsChecked = chosen.Contains(option.Name, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            _syncingFrameworks = false;
        }
    }

    [RelayCommand]
    private void Reset() => Value = OriginalValue;

    [RelayCommand]
    private Task BrowseAsync() => _browse?.Invoke(this) ?? Task.CompletedTask;
}
