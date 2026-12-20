using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Inputs;
using WpfStudio.Core.Layout;

namespace WpfStudio.App.Features.WindowLayouts;

/// <summary>
/// The window layouts overlay. It either saves the arrangement captured when it opened under a name (an existing name asks
/// before replacing that layout), or manages the list: rename, delete and reorder. Built-in layouts keep their names and
/// cannot be deleted.
/// </summary>
public sealed partial class WindowLayoutDialogViewModel(WindowLayoutsViewModel owner) : ObservableObject
{
    private string? _arrangement;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial bool IsSavingAs { get; private set; }

    [ObservableProperty]
    public partial bool IsManaging { get; private set; }

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    public string Title => IsSavingAs ? "Save layout as" : "Manage layouts";

    [ObservableProperty]
    public partial string Error { get; private set; } = "";

    // ------------------------------------------------------------------ Save as
    [ObservableProperty]
    public partial string Name { get; set; } = "";

    partial void OnNameChanged(string value)
    {
        ReplaceName = null;
        Error = "";
        NameChoices.NotifyTextChanged();
    }

    /// <summary>The layouts the arrangement can replace (every one but Default); any new name can still be typed.</summary>
    public EditableChoices NameChoices => field ??= new(() => Name, value => Name = value);

    /// <summary>The layout that saving will replace once the person confirms; null while nothing is to be replaced.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveLabel))]
    public partial string? ReplaceName { get; private set; }

    public string SaveLabel => ReplaceName is null ? "Save" : "Replace";

    [ObservableProperty]
    public partial bool FocusName { get; set; }

    public void OpenSaveAs(string arrangement, string suggestion)
    {
        _arrangement = arrangement;
        IsManaging = false;
        IsSavingAs = true;
        NameChoices.Replace([.. owner.Catalog.Names.Where(name => !WindowLayoutNames.Same(name, WindowLayoutNames.Default))]);
        Name = suggestion;
        ReplaceName = null;
        Error = "";
        IsOpen = true;
        FocusName = true;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!IsSavingAs || _arrangement is null) return;
        var name = WindowLayoutNames.Clean(Name);
        if (WindowLayoutNames.Problem(name) is { } problem)
        {
            Error = problem;
            FocusName = true;
            return;
        }
        if (WindowLayoutNames.Same(name, WindowLayoutNames.Default))
        {
            Error = "Default is the window's own layout, which Reset to default layout gives. Choose another name.";
            FocusName = true;
            return;
        }
        if (owner.Catalog.Find(name) is { } existing && !WindowLayoutNames.Same(ReplaceName, existing.Name))
        {
            ReplaceName = existing.Name;
            Error = $"There is a layout called {existing.Name}. Choose Replace to save the current arrangement in its place, or type another name.";
            return;
        }
        if (!await RunAsync(() => owner.SaveAsync(owner.Catalog.Find(name)?.Name ?? name, _arrangement))) return;
        Close();
    }

    // ------------------------------------------------------------------ Manage
    public ObservableCollection<WindowLayoutInfo> Items { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand), nameof(DeleteCommand), nameof(MoveUpCommand), nameof(MoveDownCommand))]
    public partial WindowLayoutInfo? Selected { get; set; }

    partial void OnSelectedChanged(WindowLayoutInfo? value)
    {
        IsConfirmingDelete = false;
        Error = "";
        NewName = value?.Name ?? "";
    }

    [ObservableProperty]
    public partial string NewName { get; set; } = "";

    [ObservableProperty]
    public partial bool IsConfirmingDelete { get; private set; }

    public void OpenManage()
    {
        IsSavingAs = false;
        IsManaging = true;
        Error = "";
        IsConfirmingDelete = false;
        Selected = Items.FirstOrDefault();
        IsOpen = true;
    }

    /// <summary>Shows the list as it is now, keeping the selection on the same layout.</summary>
    public void Refresh(WindowLayoutCatalog catalog)
    {
        var selected = Selected?.Name;
        Items.Clear();
        foreach (var layout in catalog.Layouts) Items.Add(layout);
        var keep = Items.FirstOrDefault(layout => WindowLayoutNames.Same(layout.Name, selected));
        if (!Equals(keep, Selected)) Selected = keep;
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    private bool CanEdit() => Selected is { IsBuiltIn: false };
    private bool CanMoveUp() => Selected is { } selected && Items.IndexOf(selected) > 0;
    private bool CanMoveDown() => Selected is { } selected && Items.IndexOf(selected) is var position && position >= 0 && position < Items.Count - 1;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task RenameAsync()
    {
        if (Selected is not { } layout) return;
        var name = WindowLayoutNames.Clean(NewName);
        if (WindowLayoutNames.Problem(name) is { } problem)
        {
            Error = problem;
            return;
        }
        if (WindowLayoutNames.Same(name, WindowLayoutNames.Default))
        {
            Error = "Default is the window's own layout. Choose another name.";
            return;
        }
        if (await RunAsync(() => owner.RenameAsync(layout.Name, name))) Selected = Items.FirstOrDefault(item => WindowLayoutNames.Same(item.Name, name));
    }

    /// <summary>Asks first, in the dialog itself: the second press of Delete deletes.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task DeleteAsync()
    {
        if (Selected is not { } layout) return;
        if (!IsConfirmingDelete)
        {
            IsConfirmingDelete = true;
            return;
        }
        var position = Items.IndexOf(layout);
        if (await RunAsync(() => owner.DeleteAsync(layout.Name))) Selected = Items.Count == 0 ? null : Items[Math.Min(position, Items.Count - 1)];
    }

    [RelayCommand]
    private void KeepLayout() => IsConfirmingDelete = false;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private Task MoveUpAsync() => MoveAsync(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private Task MoveDownAsync() => MoveAsync(1);

    private async Task MoveAsync(int offset)
    {
        if (Selected is not { } layout) return;
        await RunAsync(() => owner.MoveAsync(layout.Name, Items.IndexOf(layout) + offset));
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        IsSavingAs = false;
        IsManaging = false;
        _arrangement = null;
        Error = "";
        IsConfirmingDelete = false;
    }

    /// <summary>Runs a change of the list; what went wrong is shown in the dialog, where the person is looking.</summary>
    private async Task<bool> RunAsync(Func<Task> change)
    {
        try
        {
            Error = "";
            await change();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Error = exception.Message;
            return false;
        }
    }
}
