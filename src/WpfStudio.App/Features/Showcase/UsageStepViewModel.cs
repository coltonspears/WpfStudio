using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Showcase;

/// <summary>What a step can do, in the words of the list that offers it.</summary>
public sealed record UsageActionChoice(PreviewDemoAction Action, string Name);

/// <summary>A step of the usage video as the showcase edits it.</summary>
public sealed partial class UsageStepViewModel : ObservableObject
{
    public static IReadOnlyList<UsageActionChoice> Actions { get; } =
    [
        new(PreviewDemoAction.Show, "Just talk"),
        new(PreviewDemoAction.Point, "Point at"),
        new(PreviewDemoAction.Click, "Click"),
        new(PreviewDemoAction.DoubleClick, "Double-click"),
        new(PreviewDemoAction.Type, "Type into"),
        new(PreviewDemoAction.Select, "Select in"),
        new(PreviewDemoAction.Set, "Set a property of"),
        new(PreviewDemoAction.Expand, "Expand"),
        new(PreviewDemoAction.Collapse, "Collapse"),
        new(PreviewDemoAction.Scroll, "Scroll"),
        new(PreviewDemoAction.Key, "Press a key in")
    ];

    private readonly string? _audioPath;

    public UsageStepViewModel(PreviewDemoStep step)
    {
        Narration = step.Narration;
        Action = Actions.First(choice => choice.Action == step.Action);
        Target = step.Target ?? "";
        Property = step.Property ?? "";
        Value = step.Value ?? "";
        Hold = step.Hold;
        _audioPath = step.AudioPath;
    }

    [ObservableProperty]
    public partial int Number { get; set; }

    [ObservableProperty]
    public partial string Narration { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsTarget), nameof(NeedsProperty), nameof(NeedsValue), nameof(ValueHint))]
    public partial UsageActionChoice Action { get; set; }

    [ObservableProperty]
    public partial string Target { get; set; }

    [ObservableProperty]
    public partial string Property { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; }

    /// <summary>The least time the step takes, in seconds; 0 leaves it to the narration.</summary>
    [ObservableProperty]
    public partial double Hold { get; set; }

    /// <summary>What kept the step from being done in the last video, or null.</summary>
    [ObservableProperty]
    public partial string? Problem { get; set; }

    /// <summary>The step is being played now.</summary>
    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    public bool NeedsTarget => Action.Action != PreviewDemoAction.Show;
    public bool NeedsProperty => Action.Action == PreviewDemoAction.Set;
    public bool NeedsValue => Action.Action is PreviewDemoAction.Type or PreviewDemoAction.Select or PreviewDemoAction.Set or PreviewDemoAction.Scroll or PreviewDemoAction.Key;

    public string ValueHint => Action.Action switch
    {
        PreviewDemoAction.Type => "The text to type",
        PreviewDemoAction.Select => "The item's text, or #2",
        PreviewDemoAction.Scroll => "end, start or 40%",
        PreviewDemoAction.Key => "Enter, Tab, Down, F2…",
        _ => "The new value"
    };

    /// <summary>The step without what its action has no use for.</summary>
    public PreviewDemoStep ToStep() => new(Narration.Trim(), Action.Action, NeedsTarget ? Optional(Target) : null, NeedsProperty ? Optional(Property) : null,
        NeedsValue ? Value : null, Hold, _audioPath);

    private static string? Optional(string text) => text.Trim() is { Length: > 0 } value ? value : null;
}
