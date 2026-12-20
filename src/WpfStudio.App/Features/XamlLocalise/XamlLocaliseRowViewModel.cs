using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Wpf.XamlLocalise;

namespace WpfStudio.App.Features.XamlLocalise;

/// <summary>
/// One text in the table: whether it moves, under which name, and why not when it cannot. The name is checked by the
/// owning view model, because whether it is free depends on the other ticked rows.
/// </summary>
public sealed partial class XamlLocaliseRowViewModel(XamlLocaliseFinding finding, string location, Action<XamlLocaliseRowViewModel, string> changed) : ObservableObject
{
    public XamlLocaliseFinding Finding { get; } = finding;
    /// <summary>"Views/MainWindow.xaml:12".</summary>
    public string Location { get; } = location;
    public string Text => Finding.Text.Replace("\r\n", "⏎").Replace('\n', '⏎');
    /// <summary>The property, and the element it is on: "Content · Button".</summary>
    public string Property => $"{Finding.Property} · {Finding.Element}";
    public bool CanMove => Finding.CanMove;
    /// <summary>Why the row is not ticked by default, or why it cannot move; empty for a plain suggestion.</summary>
    public string Reason => Finding.Blocked ?? Finding.Note ?? (Finding.ChangesShape ? $"The text becomes the {Finding.AttributeName} attribute." : "");
    /// <summary>The name was typed in the table, so a new suggestion does not replace it.</summary>
    internal bool KeyEdited { get; set; }
    internal bool Updating { get; set; }

    [ObservableProperty]
    public partial bool IsTicked { get; set; }

    [ObservableProperty]
    public partial string Key { get; set; } = "";

    [ObservableProperty]
    public partial string KeyError { get; private set; } = "";

    /// <summary>The target already holds this exact text under <see cref="Key"/>, so nothing is added for it.</summary>
    [ObservableProperty]
    public partial bool UsesExisting { get; private set; }

    partial void OnIsTickedChanged(bool value)
    {
        if (!Updating) changed(this, nameof(IsTicked));
    }

    partial void OnKeyChanged(string value)
    {
        if (!Updating)
        {
            KeyEdited = true;
            changed(this, nameof(Key));
        }
    }

    /// <summary>Sets the name without counting it as typed.</summary>
    internal void Suggest(string key)
    {
        Updating = true;
        try
        {
            Key = key;
        }
        finally
        {
            Updating = false;
        }
    }

    internal void SetTicked(bool ticked)
    {
        Updating = true;
        try
        {
            IsTicked = ticked && CanMove;
        }
        finally
        {
            Updating = false;
        }
    }

    internal void SetCheck(string error, bool usesExisting)
    {
        KeyError = error;
        UsesExisting = usesExisting;
    }

    internal bool Matches(string filter) =>
        Finding.Text.Contains(filter, StringComparison.OrdinalIgnoreCase) || Key.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || Property.Contains(filter, StringComparison.OrdinalIgnoreCase) || Location.Contains(filter, StringComparison.OrdinalIgnoreCase);
}
