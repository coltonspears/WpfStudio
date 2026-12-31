using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.Runtime.Debugging;

public sealed partial class DebugVariableViewModel : ObservableObject
{
    private Func<int, Task<IReadOnlyList<DebugVariableViewModel>>>? loader;
    private bool loaded;
    private int reading;

    public DebugVariableViewModel(string name, string value, string? type, int reference, Func<int, Task<IReadOnlyList<DebugVariableViewModel>>>? loader = null)
    {
        Name = name;
        Value = value;
        Type = type;
        Reference = reference;
        this.loader = loader;
        OfferMembers();
    }

    public string Name { get; }
    public string Value { get; private set; }
    public string? Type { get; private set; }

    /// <summary>The type without the namespaces, which would leave little of the names in a column.</summary>
    public string ShortType => Type is null ? "" : Namespaces().Replace(Type, "");

    [GeneratedRegex(@"(?:\w+\.)+(?=\w)", RegexOptions.CultureInvariant)]
    private static partial Regex Namespaces();

    public int Reference { get; private set; }

    /// <summary>The value is not the one that the program had here when it last stopped, or it was changed by hand since.</summary>
    [ObservableProperty]
    public partial bool IsChanged { get; private set; }

    /// <summary>How many rows this one is a member of.</summary>
    public int Depth
    {
        get;
        internal set
        {
            field = value;
            foreach (var child in Children) child.Depth = value + 1;
        }
    }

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
        int current = ++reading;
        try
        {
            var values = loader is null ? [] : await loader(Reference);
            // The program stopped again meanwhile, and the members are being read as they are there.
            if (current == reading) ShowMembers(values);
        }
        catch (Exception exception)
        {
            if (current != reading) return;
            loaded = false;
            Children.Clear();
            ShowMembers([new DebugVariableViewModel("Error", exception.Message, null, 0)]);
        }
    }

    private void ShowMembers(IReadOnlyList<DebugVariableViewModel> members)
    {
        foreach (var member in members) member.Depth = Depth + 1;
        DebugValueRows.Show(Children, members);
    }

    /// <summary>A row that can be opened needs something in it before its members are read.</summary>
    private void OfferMembers()
    {
        if (Reference == 0) Children.Clear();
        else if (Children.Count == 0) Children.Add(new DebugVariableViewModel("Expand to load", "", null, 0) { Depth = Depth + 1 });
    }

    /// <summary>
    /// Takes over a value of the same name that was read later, at this stop of the program or the next. The row stays where it is
    /// and open, and knows whether the value is another one now.
    /// </summary>
    internal void Become(DebugVariableViewModel later)
    {
        bool differs = later.Value != Value;
        // At one stop only another frame gives a watch another value, which is no change.
        IsChanged = ReadAt >= 0 && later.ReadAt >= 0 && (later.ReadAt != ReadAt ? differs : later.FrameId == FrameId && (differs || IsChanged));
        loader = later.loader;
        Value = later.Value;
        Type = later.Type;
        Assign = later.Assign;
        ReadOnlyReason = later.ReadOnlyReason;
        EvaluateName = later.EvaluateName;
        ReadAt = later.ReadAt;
        FrameId = later.FrameId;
        IsError = later.IsError;
        IsEditing = false;
        EditError = "";
        ReadMembersAgain(later.Reference);
        OnPropertyChanged(string.Empty);
    }

    private void ReadMembersAgain(int reference)
    {
        Reference = reference;
        loaded = false;
        reading++;
        OfferMembers();
        if (IsExpanded && reference > 0) LoadAsync().Forget();
    }

    /// <summary>Shown in the error colour: an Immediate window line the debugger could not evaluate.</summary>
    public bool IsError { get; internal set; }

    /// <summary>
    /// Changes the value in the debugged program and returns the value as the debugger now shows it. Null when this row
    /// cannot be changed: it is not a variable or an expression, or the debugger in use cannot change values.
    /// </summary>
    public Func<string, Task<string>>? Assign { get; internal set; }
    /// <summary>Why the value cannot be changed, shown as its tooltip; empty when it can be, or when the row is not a value at all.</summary>
    public string ReadOnlyReason { get; internal set; } = "";
    public bool CanEdit => Assign is not null;
    public string ValueToolTip => CanEdit ? "Double-click or press F2 to change the value" : ReadOnlyReason.Length > 0 ? ReadOnlyReason : Value;
    /// <summary>What to know of the value, under its text in the tooltip.</summary>
    public string ValueNote => string.Join(Environment.NewLine, new[]
    {
        IsChanged ? "Changed since the program last stopped here" : "",
        CanEdit ? "Double-click or press F2 to change the value" : ReadOnlyReason,
    }.Where(note => note.Length > 0));

    [ObservableProperty] public partial bool IsEditing { get; set; }
    [ObservableProperty] public partial string EditText { get; set; } = "";
    /// <summary>The debugger's message for an assignment it refused; empty otherwise.</summary>
    [ObservableProperty] public partial string EditError { get; set; } = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CommitEditCommand))] public partial bool IsAssigning { get; set; }

    [RelayCommand] private void BeginEdit()
    {
        if (!CanEdit || IsEditing) return;
        EditText = Value; EditError = ""; IsEditing = true;
    }
    [RelayCommand] private void CancelEdit() { if (IsAssigning) return; IsEditing = false; EditError = ""; }

    private bool CanCommitEdit() => !IsAssigning;
    /// <summary>Sends the typed value. A refused one keeps the box open with the debugger's message beside it.</summary>
    [RelayCommand(CanExecute = nameof(CanCommitEdit))] private async Task CommitEditAsync()
    {
        if (Assign is not { } assign || !IsEditing) return;
        var text = EditText.Trim();
        if (text.Length == 0 || text == Value) { CancelEdit(); return; }
        IsAssigning = true; EditError = "";
        try
        {
            var shown = await assign(text);
            IsAssigning = false;
            Update(shown.Length > 0 ? shown : text, Reference);
            IsEditing = false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { IsAssigning = false; EditError = ex.Message; }
        finally { IsAssigning = false; }
    }

    /// <summary>
    /// Takes a value read again after the program's state changed. Children already loaded are read again under the new
    /// reference when the row is open, and on the next expand when it is closed.
    /// </summary>
    internal void Update(string value, int reference)
    {
        if (value != Value)
        {
            Value = value;
            IsChanged = true;
            OnPropertyChanged(nameof(Value));
            OnPropertyChanged(nameof(ValueToolTip));
        }
        if (loaded || reference != Reference) ReadMembersAgain(reference);
    }
}
