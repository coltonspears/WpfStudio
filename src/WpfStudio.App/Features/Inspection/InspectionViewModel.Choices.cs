using WpfStudio.Core.Inputs;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.Features.Inspection;

public sealed partial class InspectionViewModel
{
    /// <summary>
    /// The values the selected property's type is known to take: an enumeration's names as the inspected application
    /// reports them, true and false, the named colours, font weights and so on. The value editor is a dropdown while there
    /// are any and the text box otherwise, both over <see cref="EditedValue"/>; validating and applying are the same for either.
    /// </summary>
    public EditableChoices ValueChoices => field ??= new(() => EditedValue, value => EditedValue = value);
    /// <summary>The selected property's values are colours, so the dropdown shows each beside its name.</summary>
    public bool ValueChoicesAreColors { get; private set; }

    /// <summary>
    /// Offers the selected property's values. Not while a refresh replaces the property list: that clears the selection and
    /// puts it back, and emptying the dropdown in between would take the text from under the caret of someone typing in it.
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
}
