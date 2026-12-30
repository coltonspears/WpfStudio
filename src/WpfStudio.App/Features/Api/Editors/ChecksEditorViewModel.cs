using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The Tests section of a request: checks on its response and values to capture from it. Results appear beside the rows
/// after each send and are cleared when a row is edited. Every edit is sent on as a <see cref="RequestEditedMessage"/>.
/// </summary>
public sealed partial class ChecksEditorViewModel : ObservableRecipient, IRecipient<CheckEditedMessage>
{
    private ResponseTargets _targets = ResponseTargets.Empty;

    /// <summary>
    /// Makes an empty section, which listens to its rows on <paramref name="messenger"/> from now on.
    /// </summary>
    public ChecksEditorViewModel(IMessenger messenger)
        : base(messenger)
    {
        IsActive = true;
    }

    /// <summary>
    /// The checks on the response.
    /// </summary>
    public ObservableCollection<ResponseTestRowViewModel> Tests { get; } = [];

    /// <summary>
    /// The values taken from the response into variables.
    /// </summary>
    public ObservableCollection<ResponseCaptureRowViewModel> Captures { get; } = [];

    /// <summary>
    /// There is a test, so the table of tests is shown.
    /// </summary>
    public bool HasTests => Tests.Count > 0;

    /// <summary>
    /// There is a capture, so the table of captures is shown.
    /// </summary>
    public bool HasCaptures => Captures.Count > 0;

    /// <summary>
    /// The number of enabled tests and captures, shown beside the section's title. Empty for none.
    /// </summary>
    public string CountLabel
    {
        get
        {
            var count = Tests.Count(test => test.IsEnabled) + Captures.Count(capture => capture.IsEnabled);

            return count == 0 ? "" : count.ToString(CultureInfo.CurrentCulture);
        }
    }

    [RelayCommand]
    private void AddTest() =>
        Add(new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.Equals, Expected = "200" });

    [RelayCommand]
    private void AddCapture() => Add(new ResponseCapture { Source = CaptureSource.JsonValue });

    [RelayCommand]
    private void RemoveTest(ResponseTestRowViewModel? row)
    {
        if (row is not null && Tests.Remove(row))
        {
            OnEdited();
        }
    }

    [RelayCommand]
    private void RemoveCapture(ResponseCaptureRowViewModel? row)
    {
        if (row is not null && Captures.Remove(row))
        {
            OnEdited();
        }
    }

    /// <summary>
    /// Shows these tests and captures in place of the ones there are.
    /// </summary>
    public void Load(IEnumerable<ResponseTest> tests, IEnumerable<ResponseCapture> captures)
    {
        Tests.Clear();
        foreach (var test in tests)
        {
            AddRow(test);
        }

        Captures.Clear();
        foreach (var capture in captures)
        {
            AddRow(capture);
        }

        NotifyCounts();
    }

    /// <summary>
    /// The tests as they are saved and evaluated.
    /// </summary>
    public List<ResponseTest> ToTests() => [.. Tests.Select(row => row.ToModel())];

    /// <summary>
    /// The captures as they are saved and evaluated.
    /// </summary>
    public List<ResponseCapture> ToCaptures() => [.. Captures.Select(row => row.ToModel())];

    /// <summary>
    /// Adds a test, such as one made from a value in the response's JSON.
    /// </summary>
    public void Add(ResponseTest test)
    {
        AddRow(test);
        OnEdited();
    }

    /// <summary>
    /// Adds a capture, such as one made from a value in the response's JSON.
    /// </summary>
    public void Add(ResponseCapture capture)
    {
        AddRow(capture);
        OnEdited();
    }

    /// <summary>
    /// Puts each result beside its row. The results are in the order of the enabled rows (and, for captures, of those
    /// with a variable name), which is how they were evaluated.
    /// </summary>
    public void ShowResults(ChecksOutcome outcome)
    {
        foreach (var row in Tests)
        {
            row.ClearResult();
        }

        foreach (var row in Captures)
        {
            row.ClearResult();
        }

        foreach (var (row, result) in Tests.Where(row => row.IsEnabled).Zip(outcome.Tests))
        {
            row.Show(result);
        }

        foreach (var (row, result) in Captures.Where(row => row.IsEnabled && row.Variable.Trim().Length > 0).Zip(outcome.Captures))
        {
            row.Show(result);
        }
    }

    /// <summary>
    /// Has every row suggest what the latest response holds: its header names and JSON paths.
    /// </summary>
    public void ShowTargets(ResponseTargets targets)
    {
        _targets = targets;

        foreach (var row in Tests)
        {
            row.Targets = targets;
        }

        foreach (var row in Captures)
        {
            row.Targets = targets;
        }
    }

    /// <summary>
    /// A test or capture was typed into, which is an edit of the request.
    /// </summary>
    public void Receive(CheckEditedMessage message) => OnEdited();

    private void AddRow(ResponseTest test) =>
        Tests.Add(new ResponseTestRowViewModel(Messenger, test) { Targets = _targets });

    private void AddRow(ResponseCapture capture) =>
        Captures.Add(new ResponseCaptureRowViewModel(Messenger, capture) { Targets = _targets });

    private void OnEdited()
    {
        NotifyCounts();
        Messenger.Send<RequestEditedMessage>();
    }

    private void NotifyCounts()
    {
        OnPropertyChanged(nameof(HasTests));
        OnPropertyChanged(nameof(HasCaptures));
        OnPropertyChanged(nameof(CountLabel));
    }
}
