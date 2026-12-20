using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>
/// What a flaky check found, over the tests until it is closed: each test that did not pass every time with its pass rate, the lowest
/// first, and the first failure of the one selected.
/// </summary>
public sealed partial class TestRepeatReportViewModel : ObservableObject
{
    private readonly Action _close;
    private readonly Func<TestRepeatLine, Task> _open;

    internal TestRepeatReportViewModel(string title, string summary, IReadOnlyList<TestRepeatLine> lines, Action close, Func<TestRepeatLine, Task> open)
    {
        Title = title;
        Summary = summary;
        Lines = lines;
        _close = close;
        _open = open;
        // The first one's failure shows at once; each other's is a click away.
        SelectedLine = lines.Count > 0 ? lines[0] : null;
    }

    public string Title { get; }
    public string Summary { get; }
    public IReadOnlyList<TestRepeatLine> Lines { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FailureMessage))]
    [NotifyPropertyChangedFor(nameof(FailureStack))]
    [NotifyPropertyChangedFor(nameof(FailureTitle))]
    public partial TestRepeatLine? SelectedLine { get; set; }

    /// <summary>Over the selected test's first failure: which run it was in.</summary>
    public string FailureTitle => SelectedLine switch
    {
        null => "",
        { FirstFailure: not null } line => $"{line.Name} first failed in run {line.FirstFailedRun}",
        var line => $"{line.Name} did not fail: {line.Detail}",
    };

    public string FailureMessage => SelectedLine?.FirstFailure?.Message ?? "";

    public string FailureStack => SelectedLine?.FirstFailure?.StackTrace ?? "";

    [RelayCommand]
    private void Close() => _close();

    [RelayCommand]
    private Task GoToTestAsync(TestRepeatLine? line) => (line ?? SelectedLine) is { } chosen ? _open(chosen) : Task.CompletedTask;
}
