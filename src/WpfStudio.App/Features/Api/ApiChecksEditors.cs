using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>Passed, Failed, or empty before the request is sent; colours a row's result.</summary>
public static class CheckState
{
    public const string None = "";
    public const string Passed = "Passed";
    public const string Failed = "Failed";
}

/// <summary>One test of a request: what it looks at, how it compares, and how it went the last time the request was sent.</summary>
public sealed partial class ResponseTestRowViewModel : ObservableObject
{
    private readonly IMessenger? _messenger;

    public static IReadOnlyList<Choice<TestSubject>> Subjects { get; } = Enum.GetValues<TestSubject>()
        .Select(subject => new Choice<TestSubject>(subject, ResponseTestRules.Label(subject)))
        .ToArray();

    public ResponseTestRowViewModel(
        ResponseTest model,
        IMessenger? messenger = null)
    {
        _messenger = messenger;
        Enabled = model.Enabled;
        Subject = model.Subject;
        Target = model.Target;
        Expected = model.Expected;
        Operator = ResponseTestRules.OperatorsFor(model.Subject).Contains(model.Operator)
            ? model.Operator
            : ResponseTestRules.DefaultOperator(model.Subject);
    }

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Operators))]
    [NotifyPropertyChangedFor(nameof(NeedsTarget))]
    [NotifyPropertyChangedFor(nameof(TargetPlaceholder))]
    [NotifyPropertyChangedFor(nameof(TargetSuggestions))]
    [NotifyPropertyChangedFor(nameof(ExpectedSuggestions))]
    [NotifyPropertyChangedFor(nameof(ExpectedPlaceholder))]
    public partial TestSubject Subject { get; set; }

    [ObservableProperty]
    public partial string Target { get; set; }

    /// <summary>The header names and JSON paths of the tab's last response, which the target box suggests.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetSuggestions))]
    public partial ResponseTargets Targets { get; set; } = ResponseTargets.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsExpected))]
    [NotifyPropertyChangedFor(nameof(ExpectedSuggestions))]
    [NotifyPropertyChangedFor(nameof(ExpectedPlaceholder))]
    public partial TestOperator Operator { get; set; }

    [ObservableProperty]
    public partial string Expected { get; set; }

    /// <summary>How the last send went for this test: <see cref="CheckState"/>.</summary>
    [ObservableProperty]
    public partial string State { get; set; } = CheckState.None;

    /// <summary>Why it failed, or what was found when it passed.</summary>
    [ObservableProperty]
    public partial string ResultText { get; set; } = "";

    /// <summary>What the target box offers for the subject: the last response's headers or JSON paths; any other can be typed.</summary>
    public IReadOnlyList<string> TargetSuggestions => Subject switch
    {
        TestSubject.Header => KeepCurrent(Targets.HeaderNames.Count > 0 ? Targets.HeaderNames : ResponseTargets.CommonHeaders, Target),
        TestSubject.JsonValue => KeepCurrent(Targets.JsonPaths, Target),
        _ => [],
    };

    public IReadOnlyList<Choice<TestOperator>> Operators => ResponseTestRules.OperatorsFor(Subject)
        .Select(op => new Choice<TestOperator>(op, ResponseTestRules.Label(op, Subject)))
        .ToArray();

    public bool NeedsTarget => ResponseTestRules.NeedsTarget(Subject);

    public bool NeedsExpected => ResponseTestRules.NeedsExpected(Operator);

    public string TargetPlaceholder => Subject == TestSubject.Header ? "Content-Type" : "$.items[0].id";

    public string ExpectedPlaceholder => (Subject, Operator) switch
    {
        (TestSubject.Status, TestOperator.OneOf) => "200, 201, 204",
        (TestSubject.Status, _) => "200",
        (TestSubject.ResponseTime, _) => "500",
        (_, TestOperator.Matches) => "^[a-z]+$",
        (_, TestOperator.HasLength) => "3",
        _ => "Expected value or {{variable}}",
    };

    public IReadOnlyList<string> ExpectedSuggestions => (Subject, Operator) switch
    {
        (_, TestOperator.HasType) => ResponseTestRules.JsonTypes,
        (TestSubject.Status, TestOperator.OneOf) => ["200, 201, 204", "200, 304"],
        (TestSubject.Status, _) => ["200", "201", "204", "400", "401", "403", "404", "409", "422", "500"],
        (TestSubject.Header, _) => ["application/json", "no-cache"],
        (TestSubject.JsonValue, TestOperator.Equals or TestOperator.NotEquals) => ["true", "false", "null"],
        _ => [],
    };

    /// <summary>
    /// <paramref name="suggestions"/> with <paramref name="current"/> first when it is not among them.
    /// Keeps typed text in editable dropdowns even when a new response lacks matching suggestions.
    /// </summary>
    internal static IReadOnlyList<string> KeepCurrent(IReadOnlyList<string> suggestions, string current) =>
        current.Length == 0 || suggestions.Contains(current, StringComparer.Ordinal)
            ? suggestions
            : [current, .. suggestions];

    public ResponseTest ToModel() => new()
    {
        Enabled = Enabled,
        Subject = Subject,
        Target = Target,
        Operator = Operator,
        Expected = Expected,
    };

    internal void Show(TestResult result)
    {
        State = result.Passed ? CheckState.Passed : CheckState.Failed;
        ResultText = result.Passed
            ? (result.Actual.Length > 0 ? "Found " + result.Actual : "Passed")
            : result.Message;
    }

    partial void OnEnabledChanged(bool value)
    {
        ResetAndNotify();
    }

    partial void OnSubjectChanged(TestSubject value)
    {
        // A subject that does not allow the chosen comparison falls back to its first one.
        if (!ResponseTestRules.OperatorsFor(value).Contains(Operator))
        {
            Operator = ResponseTestRules.DefaultOperator(value);
        }

        ResetAndNotify();
    }

    partial void OnTargetChanged(string value)
    {
        ResetAndNotify();
    }

    partial void OnOperatorChanged(TestOperator value)
    {
        ResetAndNotify();
    }

    partial void OnExpectedChanged(string value)
    {
        ResetAndNotify();
    }

    private void ResetAndNotify()
    {
        State = CheckState.None;
        ResultText = "";
        _messenger?.Send(new ResponseTestRowChangedMessage(this));
    }
}

/// <summary>One capture of a request: which variable it fills, from where, and what it stored the last time.</summary>
public sealed partial class ResponseCaptureRowViewModel : ObservableObject
{
    private readonly IMessenger? _messenger;

    public static IReadOnlyList<Choice<CaptureSource>> Sources { get; } = Enum.GetValues<CaptureSource>()
        .Select(source => new Choice<CaptureSource>(source, ResponseTestRules.Label(source)))
        .ToArray();

    public ResponseCaptureRowViewModel(
        ResponseCapture model,
        IMessenger? messenger = null)
    {
        _messenger = messenger;
        Enabled = model.Enabled;
        Variable = model.Variable;
        Source = model.Source;
        Expression = model.Expression;
        Secret = model.Secret;
    }

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    public partial string Variable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsExpression))]
    [NotifyPropertyChangedFor(nameof(ExpressionPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ExpressionSuggestions))]
    public partial CaptureSource Source { get; set; }

    [ObservableProperty]
    public partial string Expression { get; set; }

    /// <summary>The header names and JSON paths of the tab's last response, which the expression box suggests.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpressionSuggestions))]
    public partial ResponseTargets Targets { get; set; } = ResponseTargets.Empty;

    [ObservableProperty]
    public partial bool Secret { get; set; }

    [ObservableProperty]
    public partial string State { get; set; } = CheckState.None;

    /// <summary>The value stored, masked for a secret, or why nothing was.</summary>
    [ObservableProperty]
    public partial string ResultText { get; set; } = "";

    public IReadOnlyList<string> ExpressionSuggestions => Source switch
    {
        CaptureSource.Header => ResponseTestRowViewModel.KeepCurrent(Targets.HeaderNames.Count > 0 ? Targets.HeaderNames : ResponseTargets.CommonHeaders, Expression),
        CaptureSource.JsonValue => ResponseTestRowViewModel.KeepCurrent(Targets.JsonPaths, Expression),
        _ => [],
    };

    public bool NeedsExpression => ResponseTestRules.NeedsExpression(Source);

    public string ExpressionPlaceholder => Source switch
    {
        CaptureSource.Header => "Location",
        CaptureSource.Regex => "token=([^&]+)",
        _ => "$.access_token",
    };

    public ResponseCapture ToModel() => new()
    {
        Enabled = Enabled,
        Variable = Variable,
        Source = Source,
        Expression = Expression,
        Secret = Secret,
    };

    internal void Show(CaptureResult result)
    {
        State = result.Captured ? CheckState.Passed : CheckState.Failed;
        ResultText = result.Captured ? "= " + result.DisplayValue : result.Message;
    }

    partial void OnEnabledChanged(bool value)
    {
        ResetAndNotify();
    }

    partial void OnVariableChanged(string value)
    {
        ResetAndNotify();
    }

    partial void OnSourceChanged(CaptureSource value)
    {
        ResetAndNotify();
    }

    partial void OnExpressionChanged(string value)
    {
        ResetAndNotify();
    }

    partial void OnSecretChanged(bool value)
    {
        ResetAndNotify();
    }

    private void ResetAndNotify()
    {
        State = CheckState.None;
        ResultText = "";
        _messenger?.Send(new ResponseCaptureRowChangedMessage(this));
    }
}

/// <summary>
/// The Tests section of a request: checks on its response and values to capture from it. Results appear beside the rows
/// after each send and are cleared when a row is edited.
/// </summary>
public sealed partial class ChecksEditorViewModel :
    ObservableObject,
    IRecipient<ResponseTestRowChangedMessage>,
    IRecipient<ResponseCaptureRowChangedMessage>,
    IDisposable
{
    private readonly IMessenger _messenger;
    private readonly HashSet<ResponseTestRowViewModel> _ownedTests = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ResponseCaptureRowViewModel> _ownedCaptures = new(ReferenceEqualityComparer.Instance);
    private ResponseTargets _targets = ResponseTargets.Empty;
    private bool _loading;

    public ChecksEditorViewModel(IMessenger? messenger = null)
    {
        _messenger = messenger ?? new WeakReferenceMessenger();
        _messenger.RegisterAll(this);
    }

    public ObservableCollection<ResponseTestRowViewModel> Tests { get; } = [];

    public ObservableCollection<ResponseCaptureRowViewModel> Captures { get; } = [];

    [ObservableProperty]
    public partial bool HasTests { get; private set; }

    [ObservableProperty]
    public partial bool HasCaptures { get; private set; }

    /// <summary>The count beside the section's title.</summary>
    [ObservableProperty]
    public partial string CountLabel { get; private set; } = "";

    public void Dispose()
    {
        _messenger.UnregisterAll(this);
        _ownedTests.Clear();
        _ownedCaptures.Clear();
    }

    public void Receive(ResponseTestRowChangedMessage message)
    {
        if (_loading || !_ownedTests.Contains(message.Source))
        {
            return;
        }

        Notify();
    }

    public void Receive(ResponseCaptureRowChangedMessage message)
    {
        if (_loading || !_ownedCaptures.Contains(message.Source))
        {
            return;
        }

        Notify();
    }

    public void Load(
        IEnumerable<ResponseTest> tests,
        IEnumerable<ResponseCapture> captures)
    {
        _loading = true;
        try
        {
            _ownedTests.Clear();
            _ownedCaptures.Clear();
            Tests.Clear();
            Captures.Clear();
            foreach (var test in tests)
            {
                AddTestRow(new ResponseTestRowViewModel(test, _messenger));
            }

            foreach (var capture in captures)
            {
                AddCaptureRow(new ResponseCaptureRowViewModel(capture, _messenger));
            }
        }
        finally
        {
            _loading = false;
        }

        SyncCounts();
    }

    public List<ResponseTest> ToTests() => Tests
        .Select(row => row.ToModel())
        .ToList();

    public List<ResponseCapture> ToCaptures() => Captures
        .Select(row => row.ToModel())
        .ToList();

    /// <summary>
    /// Puts each result beside its row. The results are in the order of the enabled rows (and, for captures, of those
    /// with a variable name), which is how they were evaluated.
    /// </summary>
    public void ShowResults(ChecksOutcome outcome)
    {
        foreach (var row in Tests)
        {
            row.State = CheckState.None;
            row.ResultText = "";
        }

        foreach (var row in Captures)
        {
            row.State = CheckState.None;
            row.ResultText = "";
        }

        foreach (var (row, result) in Tests.Where(row => row.Enabled).Zip(outcome.Tests))
        {
            row.Show(result);
        }

        foreach (var (row, result) in Captures.Where(row => row.Enabled && row.Variable.Trim().Length > 0).Zip(outcome.Captures))
        {
            row.Show(result);
        }
    }

    /// <summary>Adds a test, such as one made from a value in the response's JSON.</summary>
    public void Add(ResponseTest test)
    {
        AddTestRow(new ResponseTestRowViewModel(test, _messenger));
        Notify();
    }

    public void Add(ResponseCapture capture)
    {
        AddCaptureRow(new ResponseCaptureRowViewModel(capture, _messenger));
        Notify();
    }

    [RelayCommand]
    private void AddTest()
    {
        Add(new ResponseTest
        {
            Subject = TestSubject.Status,
            Operator = TestOperator.Equals,
            Expected = "200",
        });
    }

    [RelayCommand]
    private void AddCapture()
    {
        Add(new ResponseCapture
        {
            Source = CaptureSource.JsonValue,
        });
    }

    [RelayCommand]
    private void RemoveTest(ResponseTestRowViewModel? row)
    {
        if (row is null || !Tests.Remove(row))
        {
            return;
        }

        _ownedTests.Remove(row);
        Notify();
    }

    [RelayCommand]
    private void RemoveCapture(ResponseCaptureRowViewModel? row)
    {
        if (row is null || !Captures.Remove(row))
        {
            return;
        }

        _ownedCaptures.Remove(row);
        Notify();
    }

    private void AddTestRow(ResponseTestRowViewModel row)
    {
        row.Targets = _targets;
        _ownedTests.Add(row);
        Tests.Add(row);
    }

    private void AddCaptureRow(ResponseCaptureRowViewModel row)
    {
        row.Targets = _targets;
        _ownedCaptures.Add(row);
        Captures.Add(row);
    }

    /// <summary>Has every row suggest what the latest response holds: its header names and JSON paths.</summary>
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

    private void Notify()
    {
        SyncCounts();
        _messenger.Send(new ChecksChangedMessage(this));
    }

    private void SyncCounts()
    {
        HasTests = Tests.Count > 0;
        HasCaptures = Captures.Count > 0;
        var count = Tests.Count(test => test.Enabled) + Captures.Count(capture => capture.Enabled);
        CountLabel = count == 0
            ? ""
            : count.ToString(System.Globalization.CultureInfo.CurrentCulture);
    }
}
