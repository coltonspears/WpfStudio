using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Inputs;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.Features.Designer;

/// <summary>
/// The dropdowns that offer what is already known instead of leaving it to be typed: the values of the selected
/// property's type, and for Compiled mode the project's views and its application XAML. Each still takes typed text.
/// </summary>
public sealed partial class DesignerViewModel
{
    /// <summary>
    /// The values the selected property's type is known to take: an enumeration's names, true and false, the named
    /// colours, font weights and so on. The value editor is a dropdown while there are any and the text box otherwise,
    /// both over <see cref="EditedValue"/>; how a value is validated and applied is the same for either.
    /// </summary>
    public EditableChoices ValueChoices => field ??= new(() => EditedValue, value => EditedValue = value);
    /// <summary>The project's views by class name, for <see cref="ViewTypeName"/>.</summary>
    public EditableChoices ViewTypes => field ??= new(() => ViewTypeName, value => ViewTypeName = value);
    /// <summary>The project's application XAML by project-relative path, for <see cref="ApplicationResourcePath"/>.</summary>
    public EditableChoices ApplicationResources => field ??= new(() => ApplicationResourcePath, value => ApplicationResourcePath = value);
    /// <summary>The selected property's values are colours, so the dropdown shows each beside its name.</summary>
    public bool ValueChoicesAreColors { get; private set; }

    partial void OnEditedValueChanged(string value) => ValueChoices.NotifyTextChanged();

    /// <summary>
    /// Offers the selected property's values. Not while an inspection replaces the property list: that clears the selection
    /// and puts it back, and emptying the dropdown in between would take the text from under the caret of someone typing in it.
    /// </summary>
    private void RefreshValueChoices()
    {
        var property = SelectedProperty is { CanEdit: true } or { CanWriteSource: true } ? SelectedProperty : null;
        bool colors = property is not null && PropertyValueChoices.IsColor(property.Type);
        // The swatches are drawn from the items' own text, so they are never on while the list holds anything but colours.
        if (!colors) ShowColorSwatches(false);
        ValueChoices.Replace(property is null ? [] : PropertyValueChoices.For(property.Type, property.StandardValues));
        if (colors) ShowColorSwatches(true);
    }
    private void ShowColorSwatches(bool show)
    {
        if (show == ValueChoicesAreColors) return;
        ValueChoicesAreColors = show;
        OnPropertyChanged(nameof(ValueChoicesAreColors));
    }

    /// <summary>
    /// Reads the views and application XAML of the document's project again. Runs when the document opens, when Compiled
    /// mode is chosen and when either list is opened, so a view added since is offered without reopening the designer.
    /// </summary>
    [RelayCommand]
    private void RefreshCompiledChoices()
    {
        var choices = _document is not null && ProjectDirectory is { Length: > 0 } directory && _sourceHost is { } host
            ? host.CompiledChoices(directory) : DesignerCompiledChoices.None;
        ViewTypes.Replace(choices.ViewTypes);
        ApplicationResources.Replace(choices.ApplicationResources);
    }
}
