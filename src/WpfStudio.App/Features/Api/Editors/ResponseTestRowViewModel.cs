using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// One test of a request: what it looks at, how it compares, and how it went the last time the request was sent.
/// Every edit is sent as a <see cref="CheckEditedMessage"/>.
/// </summary>
public sealed partial class ResponseTestRowViewModel(IMessenger messenger, ResponseTest model) : ObservableRecipient(messenger)
{
    /// <summary>
    /// The parts of a response a test can look at.
    /// </summary>
    public static IReadOnlyList<Choice<TestSubject>> Subjects { get; } =
        [.. Enum.GetValues<TestSubject>().Select(subject => new Choice<TestSubject>(subject, ResponseTestRules.Label(subject)))];

    /// <summary>
    /// The test is evaluated after each send.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial bool IsEnabled { get; set; } = model.Enabled;

    /// <summary>
    /// The part of the response looked at, which decides the comparisons there are.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    [NotifyPropertyChangedFor(nameof(Operators))]
    [NotifyPropertyChangedFor(nameof(IsTargetNeeded))]
    [NotifyPropertyChangedFor(nameof(TargetPlaceholder))]
    [NotifyPropertyChangedFor(nameof(TargetSuggestions))]
    [NotifyPropertyChangedFor(nameof(ExpectedSuggestions))]
    [NotifyPropertyChangedFor(nameof(ExpectedPlaceholder))]
    public partial TestSubject Subject { get; set; } = model.Subject;

    /// <summary>
    /// The header or JSON path looked at, for a subject that has many.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string Target { get; set; } = model.Target;

    /// <summary>
    /// How what is found is compared with <see cref="Expected"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    [NotifyPropertyChangedFor(nameof(IsExpectedNeeded))]
    [NotifyPropertyChangedFor(nameof(ExpectedSuggestions))]
    [NotifyPropertyChangedFor(nameof(ExpectedPlaceholder))]
    public partial TestOperator Operator { get; set; } = Allowed(model.Operator, model.Subject);

    /// <summary>
    /// The value compared with, which can hold variables.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string Expected { get; set; } = model.Expected;

    /// <summary>
    /// The header names and JSON paths of the tab's last response, which the target box suggests.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetSuggestions))]
    public partial ResponseTargets Targets { get; set; } = ResponseTargets.Empty;

    /// <summary>
    /// How the last send went for this test: one of <see cref="CheckState"/>.
    /// </summary>
    [ObservableProperty]
    public partial string State { get; set; } = CheckState.None;

    /// <summary>
    /// Why it failed, or what was found when it passed.
    /// </summary>
    [ObservableProperty]
    public partial string ResultText { get; set; } = "";

    /// <summary>
    /// The comparisons that make sense for the subject.
    /// </summary>
    public IReadOnlyList<Choice<TestOperator>> Operators =>
        [.. ResponseTestRules.OperatorsFor(Subject).Select(comparison => new Choice<TestOperator>(comparison, ResponseTestRules.Label(comparison, Subject)))];

    /// <summary>
    /// The subject has many parts, so one has to be named in <see cref="Target"/>.
    /// </summary>
    public bool IsTargetNeeded => ResponseTestRules.NeedsTarget(Subject);

    /// <summary>
    /// The comparison is with a value, unlike "exists".
    /// </summary>
    public bool IsExpectedNeeded => ResponseTestRules.NeedsExpected(Operator);

    /// <summary>
    /// An example of a target, shown while the box is empty.
    /// </summary>
    public string TargetPlaceholder => Subject == TestSubject.Header ? "Content-Type" : "$.items[0].id";

    /// <summary>
    /// What the target box offers for the subject: the last response's headers or JSON paths. Any other can be typed.
    /// </summary>
    public IReadOnlyList<string> TargetSuggestions => Subject switch
    {
        TestSubject.Header    => Targets.HeaderNamesOrCommon().KeepCurrent(Target),
        TestSubject.JsonValue => Targets.JsonPaths.KeepCurrent(Target),
        _                     => [],
    };

    /// <summary>
    /// An example of an expected value, shown while the box is empty.
    /// </summary>
    public string ExpectedPlaceholder => (Subject, Operator) switch
    {
        (TestSubject.Status, TestOperator.OneOf) => "200, 201, 204",
        (TestSubject.Status, _)                  => "200",
        (TestSubject.ResponseTime, _)            => "500",
        (_, TestOperator.Matches)                => "^[a-z]+$",
        (_, TestOperator.HasLength)              => "3",
        _                                        => "Expected value or {{variable}}",
    };

    /// <summary>
    /// The usual values for the subject and comparison. Any other can be typed.
    /// </summary>
    public IReadOnlyList<string> ExpectedSuggestions => (Subject, Operator) switch
    {
        (_, TestOperator.HasType)                                              => ResponseTestRules.JsonTypes,
        (TestSubject.Status, TestOperator.OneOf)                               => ["200, 201, 204", "200, 304"],
        (TestSubject.Status, _)                                                => ["200", "201", "204", "400", "401", "403", "404", "409", "422", "500"],
        (TestSubject.Header, _)                                                => ["application/json", "no-cache"],
        (TestSubject.JsonValue, TestOperator.Equals or TestOperator.NotEquals) => ["true", "false", "null"],
        _                                                                      => [],
    };

    /// <summary>
    /// The test as it is saved and evaluated.
    /// </summary>
    public ResponseTest ToModel() => new()
    {
        Enabled = IsEnabled,
        Subject = Subject,
        Target = Target,
        Operator = Operator,
        Expected = Expected,
    };

    internal void Show(TestResult result)
    {
        State = result.Passed ? CheckState.Passed : CheckState.Failed;
        ResultText = result switch
        {
            { Passed: false }    => result.Message,
            { Actual.Length: 0 } => "Passed",
            _                    => "Found " + result.Actual,
        };
    }

    internal void ClearResult()
    {
        State = CheckState.None;
        ResultText = "";
    }

    // The last result is about the test as it was before the edit.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName)
    {
        ClearResult();
        Messenger.Send<CheckEditedMessage>();
    }

    partial void OnSubjectChanged(TestSubject value) => Operator = Allowed(Operator, value);

    private static TestOperator Allowed(TestOperator chosen, TestSubject subject) =>
        ResponseTestRules.OperatorsFor(subject).Contains(chosen) ? chosen : ResponseTestRules.DefaultOperator(subject);
}
