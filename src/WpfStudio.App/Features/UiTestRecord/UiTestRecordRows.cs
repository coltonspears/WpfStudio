using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.UiTestRecord;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.App.Features.UiTestRecord;

/// <summary>A recording as it is kept for a solution between sessions: the steps, and the names Generate last used.</summary>
public sealed record UiTestRecordSavedState(IReadOnlyList<UiTestRecordStep> Steps, string? ClassName = null, string? MethodName = null,
    UiTestRecordDriver Driver = UiTestRecordDriver.FlaUI, string? Project = null);

/// <summary>The program a generated test starts: the startup project's build output.</summary>
public sealed record UiTestRecordApp(string Path, string Name);

/// <summary>What came of a change the shell made for the recorder, as a sentence to show.</summary>
public sealed record UiTestRecordOutcome(bool Success, string Status);

/// <summary>A driver Generate can write the test for.</summary>
public sealed record UiTestRecordDriverChoice(UiTestRecordDriver Driver, string Label, string Detail);

/// <summary>A check Add check offers for the picked element.</summary>
public sealed record UiTestRecordCheckChoice(string Check, string Label);

/// <summary>An expected state of a check that is true or false, such as enabled or disabled.</summary>
public sealed record UiTestRecordFlagChoice(bool Value, string Label);

/// <summary>A recorded step as the list shows it: what it did, how a test finds its element, and whether that can break.</summary>
public sealed partial class UiTestRecordStepViewModel : ObservableObject
{
    private readonly Action<UiTestRecordStepViewModel> _changed;

    /// <param name="changed">Called when the user changes the step in its row: its environment variable.</param>
    public UiTestRecordStepViewModel(UiTestRecordStep step, Action<UiTestRecordStepViewModel> changed)
    {
        _changed = changed;
        Step = step;
        Variable = step.Variable ?? "";
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description), nameof(LocatorText), nameof(IsWeak), nameof(IsStrong), nameof(StrengthText),
        nameof(WeakNote), nameof(SourceText), nameof(CanAddAutomationId), nameof(ToolTip))]
    public partial UiTestRecordStep Step { get; private set; }

    /// <summary>Its place in the list, from 1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    public partial int Number { get; set; }

    public string Kind => Step.Kind;
    public string Description => UiTestRecordDescriptions.Describe(Step);
    public bool IsWindowStep => Step.Kind is UiTestRecordKinds.WindowOpened or UiTestRecordKinds.WindowClosed;
    public bool IsSecret => Step.Kind == UiTestRecordKinds.Secret;
    public string LocatorText => IsWindowStep ? UiTestRecordDescriptions.WindowLabel(Step.Window) : "Found by " + UiTestRecordDescriptions.Locator(Step.Target);
    public bool IsWeak => !IsWindowStep && Step.Target.Strength == UiTestRecordStrengths.Weak;
    public bool IsStrong => !IsWindowStep && Step.Target.Strength == UiTestRecordStrengths.Strong;
    public string StrengthText => IsWindowStep ? "" : IsWeak ? "weak" : "strong";
    /// <summary>Why the locator can break; null for a strong one.</summary>
    public string? WeakNote => IsWeak ? Step.Target.Note ?? "A test finds this element by its text or its place, which can change." : null;
    /// <summary>Where the element is written: the file and line WPF reported.</summary>
    public string? SourceText => Step.Source is { } source ? $"{FileName(source.Uri)}, line {source.Line.ToString(CultureInfo.CurrentCulture)}" : null;
    /// <summary>A weak step whose element WPF placed in XAML can be given an AutomationId there.</summary>
    public bool CanAddAutomationId => IsWeak && Step.Source is not null && !string.IsNullOrEmpty(Step.ElementType);
    public string ToolTip => $"Step {Number.ToString(CultureInfo.CurrentCulture)}: {Description}" + (Step.Note is { } note ? Environment.NewLine + note : "");

    /// <summary>The glyph of the step's kind.</summary>
    public string Icon => Step.Kind switch
    {
        UiTestRecordKinds.Click => "Pointer",
        UiTestRecordKinds.Type => "Input",
        UiTestRecordKinds.Secret => "Eye",
        UiTestRecordKinds.Select => "List",
        UiTestRecordKinds.Toggle => "Toggle",
        UiTestRecordKinds.Key => "Keyboard",
        UiTestRecordKinds.WindowOpened => "Window",
        UiTestRecordKinds.WindowClosed => "Close",
        UiTestRecordKinds.Check => "Check",
        _ => "Info",
    };

    /// <summary>A password step's environment variable, which the test reads the password from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VariableProblem))]
    public partial string Variable { get; set; }

    partial void OnVariableChanged(string value)
    {
        if (!IsSecret || UiTestRecordNames.VariableProblem(value) is not null || value == Step.Variable) return;
        Step = Step with { Variable = value };
        _changed(this);
    }

    /// <summary>Why the variable cannot be used; null when it can, and for every step that is not a password.</summary>
    public string? VariableProblem => IsSecret ? UiTestRecordNames.VariableProblem(Variable) : null;

    /// <summary>The same step with a new locator, after Add AutomationId.</summary>
    internal void Replace(UiTestRecordStep step) => Step = step;

    private static string FileName(string uri)
    {
        int cut = Math.Max(uri.LastIndexOf('/'), uri.LastIndexOf('\\'));
        return cut >= 0 && cut < uri.Length - 1 ? Uri.UnescapeDataString(uri[(cut + 1)..]) : uri;
    }
}

/// <summary>Add check: the element picked in the app, what can be checked about it and the expected value, filled from its state now.</summary>
public sealed partial class UiTestRecordCheckDraft : ObservableObject
{
    private static readonly UiTestRecordFlagChoice[] Enabled = [new(true, "enabled"), new(false, "disabled")];
    private static readonly UiTestRecordFlagChoice[] Visible = [new(true, "visible"), new(false, "hidden")];
    private static readonly UiTestRecordFlagChoice[] Checked = [new(true, "checked"), new(false, "unchecked")];

    public UiTestRecordCheckDraft(UiTestRecordElementState state)
    {
        State = state;
        var checks = new List<UiTestRecordCheckChoice>();
        if (state.Text is not null) checks.Add(new(UiTestRecordChecks.TextEquals, "Its text is"));
        if (state.ItemCount is not null) checks.Add(new(UiTestRecordChecks.ItemCount, "Its number of items is"));
        if (state.IsToggle) checks.Add(new(UiTestRecordChecks.IsChecked, "It is checked or unchecked"));
        checks.Add(new(UiTestRecordChecks.IsEnabled, "It is enabled or disabled"));
        checks.Add(new(UiTestRecordChecks.IsVisible, "It is visible or hidden"));
        Checks = checks;
        ExpectedText = state.Text ?? "";
        ExpectedCount = state.ItemCount ?? 0;
        SelectedCheck = checks[0];
    }

    public UiTestRecordElementState State { get; }
    /// <summary>The element, as the step list names it: "the button 'Save'".</summary>
    public string ElementText => State.Target is { } target ? UiTestRecordDescriptions.Label(target, State.ElementType) : "the element";
    public string LocatorText => State.Target is { } target ? "Found by " + UiTestRecordDescriptions.Locator(target) : "";
    public bool IsWeak => State.Target?.Strength == UiTestRecordStrengths.Weak;
    public IReadOnlyList<UiTestRecordCheckChoice> Checks { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsText), nameof(IsCount), nameof(IsFlag), nameof(FlagChoices), nameof(Problem))]
    public partial UiTestRecordCheckChoice SelectedCheck { get; set; }

    partial void OnSelectedCheckChanged(UiTestRecordCheckChoice value)
    {
        bool now = value.Check switch
        {
            UiTestRecordChecks.IsEnabled => State.IsEnabled,
            UiTestRecordChecks.IsVisible => State.IsVisible,
            UiTestRecordChecks.IsChecked => State.IsChecked == true,
            _ => true,
        };
        SelectedFlag = FlagChoices.FirstOrDefault(choice => choice.Value == now) ?? FlagChoices.FirstOrDefault();
    }

    public bool IsText => SelectedCheck.Check == UiTestRecordChecks.TextEquals;
    public bool IsCount => SelectedCheck.Check == UiTestRecordChecks.ItemCount;
    public bool IsFlag => !IsText && !IsCount;

    public IReadOnlyList<UiTestRecordFlagChoice> FlagChoices => SelectedCheck.Check switch
    {
        UiTestRecordChecks.IsEnabled => Enabled,
        UiTestRecordChecks.IsVisible => Visible,
        UiTestRecordChecks.IsChecked => Checked,
        _ => [],
    };

    [ObservableProperty]
    public partial UiTestRecordFlagChoice? SelectedFlag { get; set; }

    /// <summary>The text the test expects; any text, so it is typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem))]
    public partial string ExpectedText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem))]
    public partial int ExpectedCount { get; set; }

    public string? Problem =>
        IsText && ExpectedText.Length > UiTestRecordProtocol.MaximumTextLength ? $"The expected text can have at most {UiTestRecordProtocol.MaximumTextLength:N0} characters."
        : IsCount && ExpectedCount < 0 ? "The number of items cannot be below 0."
        : null;

    /// <summary>The check as a step; null while <see cref="Problem"/> says why not.</summary>
    public UiTestRecordStep? ToStep()
    {
        if (Problem is not null || State.Target is not { } target) return null;
        string value = IsText ? ExpectedText
            : IsCount ? ExpectedCount.ToString(CultureInfo.InvariantCulture)
            : SelectedFlag?.Value == false ? "false" : "true";
        return new(1, UiTestRecordKinds.Check, target, State.ElementType, value, Check: SelectedCheck.Check, Window: State.Window, Source: State.Source,
            Time: DateTimeOffset.UtcNow);
    }
}
