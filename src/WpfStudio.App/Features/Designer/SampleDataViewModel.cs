using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.Features.Designer;

/// <summary>What the sample data panel needs from the preview whose data it chooses.</summary>
public interface ISampleDataHost
{
    /// <summary>The previewed view's file; null when none is open.</summary>
    string? SampleViewPath { get; }
    /// <summary>The folder that keeps the project's own values; null for a view without a project.</summary>
    string? SampleProjectDirectory { get; }
    /// <summary>The data chosen no longer matches the preview: draw it again.</summary>
    void SampleDataChanged();
    void ReportStatus(string status);
    void OpenFile(string path);
    /// <summary>Asks the coding agent to write realistic values for the view's members.</summary>
    Task AskAgentForSampleDataAsync(string viewPath);
}

/// <summary>One of the situations sample data can stand for, as the panel offers it.</summary>
public sealed partial class SampleStateChoice(PreviewSampleState state, string name, string description, Action<PreviewSampleState> chosen) : ObservableObject
{
    public PreviewSampleState State { get; } = state;
    public string Name { get; } = name;
    public string Description { get; } = description;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        if (value) chosen(State);
    }
}

/// <summary>A member the sample data filled. Its text is the values it shows, which the user may replace.</summary>
public sealed partial class SampleMemberViewModel : ObservableObject
{
    /// <summary>What stands between two values. A comma would split a price or a sentence.</summary>
    internal const string Separator = " | ";
    private readonly Func<SampleMemberViewModel, Task> _save;
    private string _saved;

    /// <param name="own">All the values the project keeps for the member; null when it keeps none. The preview reports only the first few it used.</param>
    public SampleMemberViewModel(PreviewSampleMember member, IReadOnlyList<string>? own, Func<SampleMemberViewModel, Task> save)
    {
        Member = member;
        Own = own;
        _save = save;
        _saved = string.Join(Separator, own ?? member.Values.Distinct());
        Text = _saved;
    }

    public PreviewSampleMember Member { get; }
    internal IReadOnlyList<string>? Own { get; }
    public string Key => Member.Key;
    public string Type => Member.Type;
    public bool IsCustom => Member.IsCustom;
    public string ToolTip => IsCustom
        ? $"{Key} shows the project's own values. Clear the text to go back to generated ones."
        : $"{Key} shows generated values. Write your own, with | between them: the first item of a list gets the first value, the next the second.";

    [ObservableProperty]
    public partial string Text { get; set; }

    internal IReadOnlyList<string> Values => [.. Text.Split('|').Select(value => value.Trim()).Where(value => value.Length > 0)];

    /// <summary>Keeps the text when it was changed.</summary>
    [RelayCommand]
    private async Task CommitAsync()
    {
        if (Text.Trim() == _saved) return;
        _saved = Text.Trim();
        await _save(this);
    }
}

/// <summary>
/// The sample data panel of a preview: which situation the generated data stands for, how many items lists have, and
/// the project's own values for the members shown. Those are kept in wpfstudio.samples.json beside the project.
/// </summary>
public sealed partial class SampleDataViewModel : ObservableObject
{
    private readonly ISampleDataHost _host;
    private IReadOnlyList<PreviewSampleValue> _values = [];
    private bool _updating;

    public SampleDataViewModel(ISampleDataHost host)
    {
        _host = host;
        States =
        [
            new(PreviewSampleState.Typical, "Typical", "A few items with ordinary values", Choose),
            new(PreviewSampleState.Empty, "Empty", "Nothing to show yet: empty lists, counts of zero", Choose),
            new(PreviewSampleState.Many, "Many items", "Lists of a hundred items, to see scrolling", Choose),
            new(PreviewSampleState.LongText, "Long text", "Long names and large numbers, to see wrapping and trimming", Choose),
            new(PreviewSampleState.Busy, "Loading", "Busy flags set, nothing loaded yet", Choose),
            new(PreviewSampleState.Error, "Error", "Error flags set and error members filled", Choose)
        ];
        _updating = true;
        States[0].IsSelected = true;
        _updating = false;
    }

    public IReadOnlyList<SampleStateChoice> States { get; }
    public ObservableCollection<SampleMemberViewModel> Members { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label), nameof(IsChanged))]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    public partial PreviewSampleState State { get; private set; }

    /// <summary>The items of a list; 0 leaves the number to the state.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label), nameof(IsChanged))]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    public partial double ItemCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    public partial int Seed { get; private set; }

    /// <summary>Where the project's own values are kept.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenFileCommand))]
    public partial string? FilePath { get; private set; }

    /// <summary>Why the project's own values were not used, or null.</summary>
    [ObservableProperty]
    public partial string? Warning { get; private set; }

    public bool HasMembers => Members.Count > 0;
    public bool IsChanged => State != PreviewSampleState.Typical || ItemCount > 0 || Seed > 0;

    /// <summary>The choice in a word or two, for the button that opens the panel.</summary>
    public string Label
    {
        get
        {
            string state = State == PreviewSampleState.Typical ? "" : States.First(choice => choice.State == State).Name;
            string count = ItemCount > 0 ? $"{ItemCount:0} items" : "";
            return state.Length > 0 && count.Length > 0 ? state + ", " + count : state.Length > 0 ? state : count.Length > 0 ? count : "Sample data";
        }
    }

    /// <summary>What the preview request carries, or null when everything is generated the ordinary way.</summary>
    public PreviewSampleSettings? Settings => !IsChanged && _values.Count == 0 ? null : new(State, Seed, ItemCount > 0 ? (int)ItemCount : null, _values);

    /// <summary>Reads the project's own values again, which an editor or an agent may have changed.</summary>
    internal async Task LoadAsync(CancellationToken token)
    {
        var catalog = await PreviewSampleCatalog.LoadAsync(_host.SampleProjectDirectory, token);
        _values = catalog.Values;
        FilePath = catalog.Path;
        Warning = catalog.Warning;
        OpenFileCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Lists the members the latest preview filled.</summary>
    internal void Show(IReadOnlyList<PreviewDesignData>? data)
    {
        var members = (data ?? []).SelectMany(source => source.Members ?? []).ToArray();
        // The list stays as it is while nothing in it changed, so a render does not take the caret out of a box.
        if (members.Length == Members.Count && members.Zip(Members).All(pair => Same(pair.First, pair.Second))) return;
        Members.Clear();
        foreach (var member in members) Members.Add(new(member, OwnValues(member), SaveAsync));
        OnPropertyChanged(nameof(HasMembers));
        KeepValuesCommand.NotifyCanExecuteChanged();
    }

    private bool Same(PreviewSampleMember member, SampleMemberViewModel shown) =>
        member.Key == shown.Key && member.Type == shown.Type && member.IsCustom == shown.IsCustom && member.Values.SequenceEqual(shown.Member.Values)
        && (OwnValues(member) ?? []).SequenceEqual(shown.Own ?? []);

    /// <summary>What the file says for a member, by its full name before its short one, as the preview looks it up.</summary>
    private IReadOnlyList<string>? OwnValues(PreviewSampleMember member) => !member.IsCustom ? null
        : (_values.FirstOrDefault(value => value.Member.Equals(member.Key, StringComparison.OrdinalIgnoreCase))
            ?? _values.FirstOrDefault(value => value.Member.Equals(member.Name, StringComparison.OrdinalIgnoreCase)))?.Values;

    private void Choose(PreviewSampleState state)
    {
        foreach (var choice in States) choice.IsSelected = choice.State == state;
        if (_updating) return;
        State = state;
        _host.SampleDataChanged();
    }

    partial void OnItemCountChanged(double value)
    {
        if (!_updating) _host.SampleDataChanged();
    }

    /// <summary>Other values of the same kind.</summary>
    [RelayCommand]
    private void Shuffle()
    {
        Seed = Seed % 97 + 1;
        _host.SampleDataChanged();
    }

    [RelayCommand(CanExecute = nameof(IsChanged))]
    private void Reset()
    {
        _updating = true;
        try
        {
            Seed = 0;
            ItemCount = 0;
            State = PreviewSampleState.Typical;
            foreach (var choice in States) choice.IsSelected = choice.State == PreviewSampleState.Typical;
        }
        finally
        {
            _updating = false;
        }
        _host.SampleDataChanged();
    }

    private Task SaveAsync(SampleMemberViewModel member) => WriteAsync([new(member.Key, member.Values)],
        member.Values.Count == 0 ? $"{member.Key} shows generated values again." : $"{member.Key} now shows your values.");

    private bool CanKeepValues() => Members.Any(member => !member.IsCustom);

    /// <summary>Writes the generated values shown to the project's file, as a start for editing them there. The project's own stay as they are.</summary>
    [RelayCommand(CanExecute = nameof(CanKeepValues))]
    private Task KeepValuesAsync() => WriteAsync([.. Members.Where(member => !member.IsCustom && member.Values.Count > 0).Select(member => new PreviewSampleValue(member.Key, member.Values))],
        $"The values shown are kept in {PreviewSampleCatalog.FileName}.");

    private async Task WriteAsync(IReadOnlyList<PreviewSampleValue> values, string done)
    {
        if (_host.SampleProjectDirectory is not { } directory)
        {
            _host.ReportStatus("Your own sample values are kept with a project. Open the view from a loaded project.");
            return;
        }
        try
        {
            await PreviewSampleCatalog.SaveAsync(directory, values);
            _host.SampleDataChanged();
            _host.ReportStatus(done);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            _host.ReportStatus($"The sample values were not saved: {exception.Message}");
        }
    }

    private bool CanOpenFile() => FilePath is { } path && File.Exists(path);

    [RelayCommand(CanExecute = nameof(CanOpenFile))]
    private void OpenFile() => _host.OpenFile(FilePath!);

    [RelayCommand]
    private Task AskAgentAsync() => _host.SampleViewPath is { } view ? _host.AskAgentForSampleDataAsync(view) : Task.CompletedTask;
}
