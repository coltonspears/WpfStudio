namespace WpfStudio.Contracts;

/// <summary>What a step of a usage video does to the view.</summary>
public enum PreviewDemoAction
{
    /// <summary>Only shows the view while the narration is read.</summary>
    Show,
    /// <summary>Moves the pointer to the target and outlines it.</summary>
    Point,
    Click,
    DoubleClick,
    /// <summary>Types the value into the target, letter by letter.</summary>
    Type,
    /// <summary>Chooses the item named by the value, or by "#2" for the second, in a list, combo box, tab control or tree.</summary>
    Select,
    /// <summary>Gives the target's property a value. The target "data" is the view's data context.</summary>
    Set,
    Expand,
    Collapse,
    /// <summary>Scrolls the target to the value: "end", "start", or how far down as a percentage.</summary>
    Scroll,
    /// <summary>Presses the key named by the value, such as Enter or Down.</summary>
    Key
}

/// <summary>
/// One step of a usage video. <paramref name="Target"/> names an element by its x:Name, its automation id, the text it
/// shows, or its type, with "#2" after it for the second of several. <paramref name="Hold"/> is the least time the step
/// takes in seconds; it always lasts as long as its narration. <paramref name="AudioPath"/> is the narration as a WAV file.
/// </summary>
public sealed record PreviewDemoStep(string Narration = "", PreviewDemoAction Action = PreviewDemoAction.Show, string? Target = null,
    string? Property = null, string? Value = null, double Hold = 0, string? AudioPath = null);

/// <summary>
/// Records the view being used, into an MP4 file. With <paramref name="Live"/> the steps are what the user does in the
/// view until the recording is stopped; otherwise the preview plays <paramref name="Steps"/> itself.
/// <paramref name="StillsDirectory"/> receives a picture of the end of every step.
/// </summary>
public sealed record PreviewDemoRequest(long Version, string VideoPath, IReadOnlyList<PreviewDemoStep> Steps, string? Title = null,
    int Width = 1280, int Height = 720, int FramesPerSecond = 30, bool Captions = true, bool Dark = false, string? StillsDirectory = null, bool Live = false)
{
    public const int MaximumSteps = 60;
    /// <summary>The longest video, in seconds.</summary>
    public const int MaximumDuration = 600;
}

public enum PreviewDemoStage { None, Recording, Completed, Failed, Cancelled }

/// <summary>When a step was on screen, in seconds from the start, and what kept it from doing what it should.</summary>
public sealed record PreviewDemoStepResult(double Start, double End, string? StillPath = null, string? Problem = null);

/// <param name="Step">The step being played, counted from 1.</param>
/// <param name="Results">The steps played so far.</param>
/// <param name="Recorded">What the user did during a live recording, as steps to play again.</param>
public sealed record PreviewDemoStatus(PreviewDemoStage Stage, int Step = 0, int Steps = 0, double Seconds = 0, string? VideoPath = null,
    IReadOnlyList<PreviewDemoStepResult>? Results = null, IReadOnlyList<PreviewDemoStep>? Recorded = null, string? Error = null);

/// <summary>An element a usage video can work with, and the name a step calls it by.</summary>
/// <param name="Text">What the element shows, if anything.</param>
/// <param name="Options">The items that can be selected, for a list of them.</param>
public sealed record PreviewDemoTarget(string Name, string Type, IReadOnlyList<PreviewDemoAction> Actions, PreviewBounds Bounds, string? Text = null, string? State = null,
    IReadOnlyList<string>? Options = null);

/// <summary>A property the control itself declares, which a step can set.</summary>
public sealed record PreviewDemoProperty(string Name, string Type, string Value, IReadOnlyList<string>? Options = null);

/// <summary>What there is to show and use in a view.</summary>
/// <param name="Properties">The dependency properties the view's own class declares.</param>
/// <param name="Data">The properties of the view's data context.</param>
public sealed record PreviewDemoDescription(long Version, bool Available, string? ViewType = null, IReadOnlyList<PreviewDemoTarget>? Targets = null,
    IReadOnlyList<PreviewDemoProperty>? Properties = null, IReadOnlyList<PreviewDemoProperty>? Data = null, string? Error = null);
