namespace WpfStudio.Inspection.Protocol;

/// <summary>
/// Recording a UI test from the running application. The IDE starts and stops a recording with a request pair; while it records,
/// the agent sends the steps it observes as <see cref="StepsNotification"/> messages with id 0, which answer no request. An agent
/// offers this with the <see cref="Capability"/> capability, and an IDE without it never starts a recording, so it never receives one.
/// </summary>
public static class UiTestRecordProtocol
{
    public const string Capability = "uitest-record";
    public const string StartKind = "uitest-record-start";
    public const string StopKind = "uitest-record-stop";
    public const string DescribeKind = "uitest-record-describe";
    /// <summary>The kind of the agent's unsolicited message, sent with id 0.</summary>
    public const string StepsNotification = "uitest-record-steps";
    /// <summary>The most steps a recording keeps; later steps are dropped and the state says so.</summary>
    public const int MaximumSteps = 2000;
    /// <summary>The most steps one notification carries.</summary>
    public const int MaximumStepsPerNotification = 200;
    /// <summary>Typed text longer than this is cut, and the step's note says so.</summary>
    public const int MaximumTextLength = 4000;
    /// <summary>Names, titles, item texts and locator values longer than this are cut.</summary>
    public const int MaximumLabelLength = 256;
    public const int MaximumPathLength = 16;

    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal)
    {
        UiTestRecordKinds.Click, UiTestRecordKinds.Type, UiTestRecordKinds.Secret, UiTestRecordKinds.Select, UiTestRecordKinds.Toggle,
        UiTestRecordKinds.Key, UiTestRecordKinds.WindowOpened, UiTestRecordKinds.WindowClosed, UiTestRecordKinds.Check,
    };

    private static readonly HashSet<string> LocatorKinds = new(StringComparer.Ordinal)
    {
        UiTestRecordLocatorKinds.AutomationId, UiTestRecordLocatorKinds.Name, UiTestRecordLocatorKinds.AutomationName,
        UiTestRecordLocatorKinds.Text, UiTestRecordLocatorKinds.Path, UiTestRecordLocatorKinds.None,
    };

    private static readonly HashSet<string> Checks = new(StringComparer.Ordinal)
    {
        UiTestRecordChecks.TextEquals, UiTestRecordChecks.IsEnabled, UiTestRecordChecks.IsVisible, UiTestRecordChecks.IsChecked, UiTestRecordChecks.ItemCount,
    };

    /// <summary>Whether a step from the agent, or from a saved recording, is well formed and within the limits. Anything else is refused whole.</summary>
    public static bool IsValid(UiTestRecordStep? step) =>
        step is not null && step.Sequence > 0 && step.Kind is { } kind && Kinds.Contains(kind) && IsValid(step.Target)
        && Fits(step.Value, MaximumTextLength + 1) && Fits(step.ElementType, 512) && Fits(step.Variable, MaximumLabelLength) && Fits(step.Note, 2000)
        && (step.Check is null || Checks.Contains(step.Check)) && (kind != UiTestRecordKinds.Check || step.Check is not null)
        && (step.Index is null or >= 0)
        && (step.Window is null || Fits(step.Window.Title, MaximumLabelLength + 1) && Fits(step.Window.AutomationId, MaximumLabelLength + 1))
        && (step.Source is null || step.Source.Uri is { Length: > 0 and <= 2048 } && step.Source.Line > 0 && step.Source.Column > 0);

    public static bool IsValid(UiTestRecordLocator? locator) =>
        locator is not null && locator.Kind is { } kind && LocatorKinds.Contains(kind)
        && locator.Strength is UiTestRecordStrengths.Strong or UiTestRecordStrengths.Weak
        && Fits(locator.Value, MaximumLabelLength + 1) && Fits(locator.ControlType, 64) && Fits(locator.Note, 500)
        && (locator.Path is null || locator.Path.Count <= MaximumPathLength && locator.Path.All(part => part is not null && part.Index >= 0 && part.ControlType is { Length: > 0 and <= 64 }))
        && (kind is UiTestRecordLocatorKinds.None or UiTestRecordLocatorKinds.Path || !string.IsNullOrEmpty(locator.Value));

    public static bool IsStrong(UiTestRecordLocator? locator) => locator?.Strength == UiTestRecordStrengths.Strong;

    private static bool Fits(string? text, int maximum) => text is null || text.Length <= maximum;
}

/// <summary>What a step does.</summary>
public static class UiTestRecordKinds
{
    /// <summary>A left click on a button, menu item, hyperlink or other element.</summary>
    public const string Click = "click";
    /// <summary>Text typed into a text box; <see cref="UiTestRecordStep.Value"/> is the field's whole text when typing stopped.</summary>
    public const string Type = "type";
    /// <summary>Text typed into a password box. Its text is never read: the test fills it from <see cref="UiTestRecordStep.Variable"/>.</summary>
    public const string Secret = "secret";
    /// <summary>An item selected in a list, combo box, tab control or data grid.</summary>
    public const string Select = "select";
    /// <summary>A check box, radio button or toggle button checked or unchecked; the value is true, false or null.</summary>
    public const string Toggle = "toggle";
    /// <summary>A shortcut (Ctrl, Alt or a function key), Enter or Escape; the value is the gesture, such as Ctrl+S.</summary>
    public const string Key = "key";
    public const string WindowOpened = "window-opened";
    public const string WindowClosed = "window-closed";
    /// <summary>An assertion the user added in the IDE; <see cref="UiTestRecordStep.Check"/> says which.</summary>
    public const string Check = "check";
}

/// <summary>How a step finds its element, strongest first.</summary>
public static class UiTestRecordLocatorKinds
{
    /// <summary>AutomationProperties.AutomationId.</summary>
    public const string AutomationId = "automation-id";
    /// <summary>x:Name, which WPF reports as the AutomationId when none is set.</summary>
    public const string Name = "name";
    /// <summary>AutomationProperties.Name with the control type.</summary>
    public const string AutomationName = "automation-name";
    /// <summary>The element's visible text with the control type.</summary>
    public const string Text = "text";
    /// <summary>Control types and indexes from the window down.</summary>
    public const string Path = "path";
    /// <summary>Nothing finds it; the step only says where it happened.</summary>
    public const string None = "none";
}

public static class UiTestRecordStrengths
{
    public const string Strong = "strong";
    public const string Weak = "weak";
}

/// <summary>What a check step asserts.</summary>
public static class UiTestRecordChecks
{
    public const string TextEquals = "text-equals";
    public const string IsEnabled = "is-enabled";
    public const string IsVisible = "is-visible";
    public const string IsChecked = "is-checked";
    public const string ItemCount = "item-count";
}

/// <param name="ControlType">The UI Automation control type's programmatic name, such as Button or Pane.</param>
/// <param name="Index">Among the children of that control type, counted from 0.</param>
public sealed record UiTestRecordPathPart(string ControlType, int Index);

/// <summary>
/// How a test finds an element. <paramref name="Value"/> is the AutomationId, name or text; <paramref name="ControlType"/> the UI Automation
/// control type (Button, Edit, ComboBox…) that narrows a name or text. A weak locator can match another element or stop matching when the
/// text changes; <paramref name="Note"/> says why it is weak.
/// </summary>
public sealed record UiTestRecordLocator(string Kind, string Strength, string? Value = null, string? ControlType = null,
    IReadOnlyList<UiTestRecordPathPart>? Path = null, string? Note = null);

/// <summary>The window a step happened in: its title and AutomationId (or x:Name).</summary>
public sealed record UiTestRecordWindow(string? Title, string? AutomationId);

/// <summary>
/// One recorded step. <paramref name="Sequence"/> counts from 1 within a recording. <paramref name="ElementType"/> is the element's
/// runtime type. <paramref name="Value"/> depends on the kind: the typed text, the selected item's text, the toggle state (true, false or
/// null), the key gesture, or a check's expected value. <paramref name="Index"/> is the selected item's index; <paramref name="ItemByText"/>
/// says the item's text is what UI Automation reports as its name, so a test can select it by text rather than by index.
/// <paramref name="Source"/> is where the element is written in XAML, when WPF knows it.
/// </summary>
public sealed record UiTestRecordStep(long Sequence, string Kind, UiTestRecordLocator Target, string? ElementType = null, string? Value = null,
    int? Index = null, bool ItemByText = false, string? Check = null, string? Variable = null, UiTestRecordWindow? Window = null,
    InspectionSourceHint? Source = null, DateTimeOffset Time = default, string? Note = null);

/// <param name="MaximumSteps">The agent keeps at most this many, and never more than <see cref="UiTestRecordProtocol.MaximumSteps"/>.</param>
public sealed record UiTestRecordStartRequest(int MaximumSteps = UiTestRecordProtocol.MaximumSteps);

public sealed record UiTestRecordStopRequest(bool Discard = false);

/// <summary>
/// Where a recording stands. <paramref name="Recording"/> numbers the agent's recordings, so the IDE can tell a late step of an earlier one
/// apart. Stop returns every step of the recording in <paramref name="Steps"/>, with typing still under way completed first.
/// </summary>
public sealed record UiTestRecordState(bool IsRecording, long Recording, int StepCount, bool CapReached, string? Status = null,
    IReadOnlyList<UiTestRecordStep>? Steps = null);

/// <summary>Steps the agent observed since its last notification, in order.</summary>
public sealed record UiTestRecordStepNotification(long Recording, IReadOnlyList<UiTestRecordStep> Steps, bool CapReached = false, string? Status = null);

/// <summary>Describes an element of the latest tree for a check: how to find it and its state now.</summary>
public sealed record UiTestRecordDescribeRequest(string NodeId);

/// <param name="Text">What a test would read as its text: a text box's text, a selector's selected item, or the visible text.</param>
/// <param name="IsChecked">Null when the element is not a toggle, or is indeterminate.</param>
/// <param name="ItemCount">Null when the element has no items.</param>
public sealed record UiTestRecordElementState(bool Available, string? Status = null, UiTestRecordLocator? Target = null, string? ElementType = null,
    UiTestRecordWindow? Window = null, InspectionSourceHint? Source = null, string? Text = null, bool IsEnabled = false, bool IsVisible = false,
    bool? IsChecked = null, int? ItemCount = null, bool IsToggle = false);
