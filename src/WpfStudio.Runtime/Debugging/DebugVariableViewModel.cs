using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.Runtime.Debugging;

public sealed partial class DebugVariableViewModel : ObservableObject
{
    private readonly Func<int, Task<IReadOnlyList<DebugVariableViewModel>>>? loader;
    private bool loaded;

    public DebugVariableViewModel(string name, string value, string? type, int reference, Func<int, Task<IReadOnlyList<DebugVariableViewModel>>>? loader = null)
    {
        Name = name;
        Value = value;
        Type = type;
        Reference = reference;
        this.loader = loader;
        if (reference > 0) Children.Add(new DebugVariableViewModel("Expand to load", "", null, 0));
    }

    public string Name { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValueToolTip))]
    [NotifyPropertyChangedFor(nameof(CanVisualise))]
    [NotifyPropertyChangedFor(nameof(VisualiserToolTip))]
    public partial string Value { get; private set; } = "";

    public string? Type { get; }
    public int Reference { get; private set; }
    public ObservableCollection<DebugVariableViewModel> Children { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !loaded && Reference > 0) LoadAsync().Forget();
    }

    private async Task LoadAsync()
    {
        loaded = true;
        try
        {
            var values = loader is null ? [] : await loader(Reference);
            Children.Clear();
            foreach (var value in values) Children.Add(value);
        }
        catch (Exception ex)
        {
            Children.Clear();
            Children.Add(new DebugVariableViewModel("Error", ex.Message, null, 0));
            loaded = false;
        }
    }

    /// <summary>Shown in the error colour: an Immediate window line the debugger could not evaluate.</summary>
    public bool IsError { get; init; }

    /// <summary>
    /// Changes the value in the debugged program and returns the value as the debugger now shows it. Null when this row
    /// cannot be changed: it is not a variable or an expression, or the debugger in use cannot change values.
    /// </summary>
    public Func<string, Task<string>>? Assign { get; init; }
    /// <summary>Why the value cannot be changed, shown as its tooltip; empty when it can be, or when the row is not a value at all.</summary>
    public string ReadOnlyReason { get; init; } = "";
    public bool CanEdit => Assign is not null;
    public string ValueToolTip => CanEdit ? "Double-click or press F2 to change the value" : ReadOnlyReason.Length > 0 ? ReadOnlyReason : Value;

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string EditText { get; set; } = "";

    /// <summary>The debugger's message for an assignment it refused; empty otherwise.</summary>
    [ObservableProperty]
    public partial string EditError { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitEditCommand))]
    public partial bool IsAssigning { get; set; }

    [RelayCommand]
    private void BeginEdit()
    {
        if (!CanEdit || IsEditing) return;
        EditText = Value;
        EditError = "";
        IsEditing = true;
    }

    [RelayCommand]
    private void CancelEdit()
    {
        if (IsAssigning) return;
        IsEditing = false;
        EditError = "";
    }

    private bool CanCommitEdit() => !IsAssigning;

    /// <summary>Sends the typed value. A refused one keeps the box open with the debugger's message beside it.</summary>
    [RelayCommand(CanExecute = nameof(CanCommitEdit))]
    private async Task CommitEditAsync()
    {
        if (Assign is not { } assign || !IsEditing) return;
        var text = EditText.Trim();
        if (text.Length == 0 || text == Value)
        {
            CancelEdit();
            return;
        }
        IsAssigning = true;
        EditError = "";
        try
        {
            var shown = await assign(text);
            IsAssigning = false;
            Update(shown.Length > 0 ? shown : text, Reference);
            IsEditing = false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            IsAssigning = false;
            EditError = ex.Message;
        }
        finally
        {
            IsAssigning = false;
        }
    }

    /// <summary>
    /// Takes a value read again after the program's state changed. Children already loaded are read again under the new
    /// reference when the row is open, and on the next expand when it is closed.
    /// </summary>
    internal void Update(string value, int reference)
    {
        Value = value;
        var changedReference = reference != Reference;
        Reference = reference;
        if (!loaded && !changedReference) return;
        loaded = false;
        Children.Clear();
        if (reference > 0) Children.Add(new DebugVariableViewModel("Expand to load", "", null, 0));
        if (IsExpanded && reference > 0) LoadAsync().Forget();
    }
}
