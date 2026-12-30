using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// One capture of a request: which variable it fills, from where, and what it stored the last time. Every edit is sent
/// as a <see cref="CheckEditedMessage"/>.
/// </summary>
public sealed partial class ResponseCaptureRowViewModel(IMessenger messenger, ResponseCapture model) : ObservableRecipient(messenger)
{
    /// <summary>
    /// The parts of a response a value can be taken from.
    /// </summary>
    public static IReadOnlyList<Choice<CaptureSource>> Sources { get; } =
        [.. Enum.GetValues<CaptureSource>().Select(source => new Choice<CaptureSource>(source, ResponseTestRules.Label(source)))];

    /// <summary>
    /// The value is captured after each send.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial bool IsEnabled { get; set; } = model.Enabled;

    /// <summary>
    /// The variable that gets the value.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string Variable { get; set; } = model.Variable;

    /// <summary>
    /// The part of the response the value is taken from.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    [NotifyPropertyChangedFor(nameof(IsExpressionNeeded))]
    [NotifyPropertyChangedFor(nameof(ExpressionPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ExpressionSuggestions))]
    public partial CaptureSource Source { get; set; } = model.Source;

    /// <summary>
    /// The header, JSON path or pattern that finds the value.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string Expression { get; set; } = model.Expression;

    /// <summary>
    /// The variable is stored as a secret, and its value is masked here.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial bool IsSecret { get; set; } = model.Secret;

    /// <summary>
    /// The header names and JSON paths of the tab's last response, which the expression box suggests.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpressionSuggestions))]
    public partial ResponseTargets Targets { get; set; } = ResponseTargets.Empty;

    /// <summary>
    /// How the last send went for this capture: one of <see cref="CheckState"/>.
    /// </summary>
    [ObservableProperty]
    public partial string State { get; set; } = CheckState.None;

    /// <summary>
    /// The value stored, masked for a secret, or why nothing was.
    /// </summary>
    [ObservableProperty]
    public partial string ResultText { get; set; } = "";

    /// <summary>
    /// The source has many values, so <see cref="Expression"/> has to find one.
    /// </summary>
    public bool IsExpressionNeeded => ResponseTestRules.NeedsExpression(Source);

    /// <summary>
    /// An example of an expression, shown while the box is empty.
    /// </summary>
    public string ExpressionPlaceholder => Source switch
    {
        CaptureSource.Header => "Location",
        CaptureSource.Regex  => "token=([^&]+)",
        _                    => "$.access_token",
    };

    /// <summary>
    /// What the expression box offers: the last response's headers or JSON paths. Any other can be typed.
    /// </summary>
    public IReadOnlyList<string> ExpressionSuggestions => Source switch
    {
        CaptureSource.Header    => Targets.HeaderNamesOrCommon().KeepCurrent(Expression),
        CaptureSource.JsonValue => Targets.JsonPaths.KeepCurrent(Expression),
        _                       => [],
    };

    /// <summary>
    /// The capture as it is saved and evaluated.
    /// </summary>
    public ResponseCapture ToModel() => new()
    {
        Enabled = IsEnabled,
        Variable = Variable,
        Source = Source,
        Expression = Expression,
        Secret = IsSecret,
    };

    internal void Show(CaptureResult result)
    {
        State = result.Captured ? CheckState.Passed : CheckState.Failed;
        ResultText = result.Captured ? "= " + result.DisplayValue : result.Message;
    }

    internal void ClearResult()
    {
        State = CheckState.None;
        ResultText = "";
    }

    // The last result is about the capture as it was before the edit.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName)
    {
        ClearResult();
        Messenger.Send<CheckEditedMessage>();
    }
}
