using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.Core.Inputs;

/// <summary>
/// What an editable dropdown offers beside the text typed into it. The dropdown binds its list to <see cref="Items"/> and
/// its text to <see cref="Text"/> rather than to the owner's property, for one reason: a WPF ComboBox empties its text
/// when the list under a chosen item is replaced, and a two-way binding would write that empty text into the owner as
/// if it had been typed. A write that arrives while the list is being replaced is dropped here, and the owner's text is
/// shown again afterwards. Any other text is passed on as typed: the list suggests, it does not restrict.
/// </summary>
public sealed class EditableChoices(Func<string> read, Action<string> write) : ObservableObject
{
    private bool _replacing;

    public IReadOnlyList<string> Items { get; private set; } = [];
    public bool HasItems => Items.Count > 0;

    public string Text
    {
        get => read();
        set
        {
            if (_replacing) return;
            value ??= "";
            if (value != read()) write(value);
        }
    }

    /// <summary>The owner's value changed by other means than the dropdown: show it there.</summary>
    public void NotifyTextChanged() => OnPropertyChanged(nameof(Text));

    /// <summary>Offers other items. The same items in the same order change nothing, so a refresh does not disturb an open list.</summary>
    public void Replace(IReadOnlyList<string> items)
    {
        if (ReferenceEquals(Items, items) || Items.SequenceEqual(items, StringComparer.Ordinal)) return;
        _replacing = true;
        try
        {
            Items = items;
            OnPropertyChanged(nameof(Items));
            OnPropertyChanged(nameof(HasItems));
        }
        finally
        {
            _replacing = false;
        }
        OnPropertyChanged(nameof(Text));
    }
}
