using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Resources;
using WpfStudio.Core.Resx;

namespace WpfStudio.App.ViewModels;

/// <summary>The .resx table view of an editor tab, and moving the string under the caret into a .resx.</summary>
public sealed partial class EditorViewModel
{
    public bool IsResx => State.Extension == ".resx";

    /// <summary>The table over this .resx document and its culture files; null for other files. Set by the shell.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResxViewSwitchLabel), nameof(ResxViewSwitchHint))]
    public partial ResxTableViewModel? ResxTable { get; set; }

    /// <summary>True while the table covers the XML text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResxViewSwitchLabel), nameof(ResxViewSwitchHint))]
    public partial bool ShowsResxTable { get; set; }

    public string ResxViewSwitchLabel => ShowsResxTable ? "XML" : "Table";
    public string ResxViewSwitchHint => ShowsResxTable ? "Edit the file as XML text" : "Edit the resources and their translations in a table";
    /// <summary>Told when the user switches between the table and the XML, so the next .resx opens the same way.</summary>
    public Action<bool>? ResxViewChosen { get; set; }

    [RelayCommand]
    private void SwitchResxView()
    {
        if (ResxTable is null) return;
        ShowsResxTable = !ShowsResxTable;
        ResxViewChosen?.Invoke(ShowsResxTable);
    }

    /// <summary>The shell's "Move to resource…": asks for the target and the key, then shows the change for review.</summary>
    public Func<EditorViewModel, Task>? MoveToResourceHandler { get; set; }
    public bool CanMoveToResource => (IsCSharp || IsXaml) && !IsReadOnly;

    /// <summary>True when the caret is in a string literal or XAML attribute text that can move; cheap enough for a menu that opens.</summary>
    public bool CanMoveStringAt(int offset)
    {
        if (!CanMoveToResource) return false;
        var found = IsCSharp ? StringLiteralLocator.FindCSharp(State.Content, offset) : StringLiteralLocator.FindXamlAttribute(State.Content, offset);
        return found is { CanMove: true };
    }

    [RelayCommand]
    private async Task MoveToResourceAsync()
    {
        if (MoveToResourceHandler is { } move && CanMoveToResource) await move(this);
    }
}
