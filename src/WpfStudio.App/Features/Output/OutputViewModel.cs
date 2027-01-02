using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.Features.Output;

/// <summary>The Output pane: everything the IDE's operations print, together and apart by source.</summary>
public sealed partial class OutputViewModel : ObservableObject
{
    private readonly Func<OutputLocation, Task> _open;

    /// <param name="open">Opens a place in a file that a line of the output names.</param>
    public OutputViewModel(Func<OutputLocation, Task> open)
    {
        _open = open;
        Logs = [All];
        Selected = All;
    }

    /// <summary>Every source's lines, in the order they came.</summary>
    public OutputLog All { get; } = new("All");

    /// <summary>What can be shown: <see cref="All"/>, and each source that has written something.</summary>
    public ObservableCollection<OutputLog> Logs { get; }

    [ObservableProperty]
    public partial OutputLog Selected { get; set; }

    [ObservableProperty]
    public partial bool WordWrap { get; set; }

    public void Append(string text, string source)
    {
        if (string.IsNullOrEmpty(text)) return;
        LogOf(source).Append(text);
        All.Append(text);
    }

    /// <summary>
    /// An operation is about to write: the logs of its sources start empty, and so does <see cref="All"/>. Whoever was looking at
    /// another source's log is taken to the operation's last one, as the operation was asked for.
    /// </summary>
    public void Begin(params string[] sources)
    {
        var logs = sources.Select(LogOf).ToArray();
        foreach (var log in logs) log.Clear();
        All.Clear();
        if (!ReferenceEquals(Selected, All) && !logs.Contains(Selected)) Selected = logs[^1];
    }

    [RelayCommand]
    private void Clear()
    {
        if (ReferenceEquals(Selected, All))
        {
            foreach (var log in Logs) log.Clear();
        }
        else
        {
            Selected.Clear();
        }
    }

    [RelayCommand]
    private Task OpenLocationAsync(OutputLocation? location) => location is null ? Task.CompletedTask : _open(location);

    /// <summary>
    /// Adds text that has its own line breaks, as extensions write it.
    /// </summary>
    public void Write(string text, string source)
    {
        LogOf(source).Write(text);
        All.Write(text);
    }

    /// <summary>
    /// Empties one log.
    /// </summary>
    public void Empty(string source) => LogOf(source).Clear();

    /// <summary>
    /// Shows one log.
    /// </summary>
    public void Select(string source) => Selected = LogOf(source);

    private OutputLog LogOf(string source)
    {
        if (Logs.FirstOrDefault(log => log.Name == source) is { } known) return known;
        var log = new OutputLog(source);
        Logs.Add(log);
        return log;
    }
}
