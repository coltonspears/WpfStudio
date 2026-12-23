using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.Usage;

namespace WpfStudio.Mcp.Tools;

/// <summary>A view, or a control of the view's project in a line of markup.</summary>
/// <param name="Path">The view, or any .xaml file of the control's project.</param>
/// <param name="Control">The control's class, with or without its namespace; null for the view.</param>
/// <param name="Width">The size the view is shown at; without both, the script's, or the view's own.</param>
/// <param name="Markup">How the control is written; null takes the script's sample, or the control without properties.</param>
public sealed record UsageCall(string Path, string? Control = null, string? Markup = null, PreviewSampleSettings? Sample = null, double? Width = null, double? Height = null);

/// <param name="Name">What the files are named after.</param>
/// <param name="Controls">The controls of the view's project, by full name.</param>
/// <param name="Script">The script kept from the last video, or null.</param>
public sealed record UsageView(PreviewSnapshot Snapshot, PreviewDemoDescription Description, string Name, string? Control, string? Markup,
    IReadOnlyList<string> Controls, IReadOnlyList<string> Voices, UsageScript? Script, UsageFiles Files);

/// <param name="VoiceProblem">Why the video has no voice though its script asks for one.</param>
/// <param name="Sheet">A PNG with the picture at the end of every step.</param>
public sealed record UsageMade(UsageFiles Files, UsageScript Script, double Seconds, IReadOnlyList<PreviewDemoStepResult> Results, string? VoiceProblem, byte[]? Sheet);

/// <param name="Members">What the view shows from generated data, with the first values of each.</param>
public sealed record UsageSampleValues(string File, IReadOnlyList<PreviewSampleMember> Members, string? Warning);

/// <summary>What an agent changes of a script. What is null stays as it was.</summary>
public sealed record UsageEdit(string? Title, string? Summary, IReadOnlyList<PreviewDemoStep>? Steps, string? Voice, bool? Captions, bool? Dark, IReadOnlyList<UsagePropertyNote>? Properties)
{
    /// <exception cref="InvalidOperationException">There are no steps, neither here nor kept.</exception>
    public UsageScript ApplyTo(UsageScript? kept, string title, string view, string? markup, double? width = null, double? height = null, string? control = null) => new(Title ?? kept?.Title ?? title,
        Steps ?? kept?.Steps ?? throw new InvalidOperationException("There is no script yet, so pass its steps."),
        view, markup, Summary ?? kept?.Summary, Voice ?? kept?.Voice, Captions ?? kept?.Captions ?? true, Dark ?? kept?.Dark ?? false, Properties ?? kept?.Properties, width, height, control);
}

/// <summary>
/// Shows how views and controls are used: in a preview process of its own, one call at a time. Every member may be called
/// from any thread, and throws an InvalidOperationException that says what to do when it cannot.
/// </summary>
public interface IUsageHost
{
    Task<UsageView> DescribeAsync(UsageCall call, CancellationToken cancellationToken);
    /// <summary>Makes the video, its pictures, its captions and the page, and keeps the script beside them.</summary>
    Task<UsageMade> MakeAsync(UsageCall call, UsageEdit edit, IProgress<PreviewDemoStatus>? progress, CancellationToken cancellationToken);
    /// <summary>The values a view shows from generated data, after <paramref name="values"/> were written for some.</summary>
    Task<UsageSampleValues> SampleValuesAsync(string path, IReadOnlyList<PreviewSampleValue>? values, CancellationToken cancellationToken);
}

/// <summary>A step as an agent writes it.</summary>
public sealed record UsageStepInput(
    [property: Description("What is said during the step, read aloud and shown as a caption: one or two plain sentences.")] string? Narration = null,
    [property: Description("show (only talk), point, click, doubleClick, type, select, set, expand, collapse, scroll or key.")] PreviewDemoAction Action = PreviewDemoAction.Show,
    [property: Description("The part of the view it is done to: a name from xaml_usage_describe. data is the view's data context and view its root. Not needed for show.")] string? Target = null,
    [property: Description("For set: the property to change, such as Value or IsChecked.")] string? Property = null,
    [property: Description("type: the text. select: the item's text, or #2. set: the value. scroll: end, start or 40%. key: Enter, Tab, Down, F2 and so on.")] string? Value = null,
    [property: Description("The least time the step takes, in seconds; 0 leaves it to the narration. The view is watched for 2 seconds after an action, and for longer when this is more: set it when what the step starts takes longer to finish.")] double Hold = 0);

public sealed record UsagePropertyInput(
    [property: Description("The property's name.")] string Name,
    [property: Description("What it does, in one sentence.")] string Description);

public sealed record SampleValuesInput(
    [property: Description("A member as this tool lists it, such as Order.Customer, or only its name for every type that has one.")] string Member,
    [property: Description("The values its items show, in turn. An empty list goes back to generated ones.")] IReadOnlyList<string> Values);

public sealed record UsageTargetRow(string Name, string Type, IReadOnlyList<PreviewDemoAction> Actions, string? Text = null, string? State = null, IReadOnlyList<string>? Options = null);

public sealed record UsagePropertyRow(string Name, string Type, string? Value = null, IReadOnlyList<string>? Options = null);

/// <param name="Rendered">The view was drawn. When false, note says why.</param>
/// <param name="Targets">What a step can name.</param>
/// <param name="Properties">The control's own properties, which set can change with the target view.</param>
/// <param name="Data">The data context's properties, which set can change with the target data.</param>
/// <param name="Markup">The sample markup the control is shown in.</param>
/// <param name="Script">The script of the last video.</param>
/// <param name="Page">The page that was made for it, when there is one.</param>
public sealed record XamlUsageDescription(string Name, bool Rendered, IReadOnlyList<UsageTargetRow> Targets, IReadOnlyList<UsagePropertyRow> Properties, IReadOnlyList<UsagePropertyRow> Data,
    IReadOnlyList<string> Controls, IReadOnlyList<string> Voices, string? Control = null, string? Markup = null, UsageScript? Script = null, string? Page = null, string? Note = null);

/// <param name="Problem">Why the step could not be done; the video shows it without its action.</param>
public sealed record UsageStepRow(int Step, double Start, double End, string? Narration = null, string? Problem = null);

/// <param name="Page">The page about the control, with the video, a picture of each step and its properties.</param>
/// <param name="Script">The script, from which the video can be made again.</param>
public sealed record XamlUsageVideo(string Page, string Video, string Script, double Seconds, int FailedSteps, IReadOnlyList<UsageStepRow> Steps, bool ImageAttached, string? Note = null);

/// <param name="Values">The values shown now, or their beginning.</param>
/// <param name="Written">The values come from the project's file; otherwise they are generated.</param>
public sealed record SampleMemberRow(string Member, string Type, IReadOnlyList<string> Values, bool Written);

/// <param name="File">The project's file with sample values, whether it exists or not.</param>
public sealed record XamlSampleValues(string File, IReadOnlyList<SampleMemberRow> Members, string? Note = null);

/// <summary>Sample data for the designer, and videos and pages that show how a control is used.</summary>
public sealed class UsageToolProvider(IUsageHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "usage";
    public string Title => "Usage videos and sample data";
    public string Summary => "Document a WPF view or control with a narrated video, pictures and a page, and write the sample data its preview shows.";
    public string Instructions =>
        """
        Use these to document how a WPF view or control is used, with a narrated video, and to give the designer realistic sample data.
        1. xaml_usage_describe shows the control, what can be used in it, its properties and the script it has.
        2. xaml_usage_video plays the steps you write in a fresh view, reads their text aloud with a Windows voice, and keeps the video, a picture of each step and a page about the control in docs/controls. Look at the picture it returns: correct steps that failed or do not show what is said, and call it again. Narrate for a user of the control: what to do and what happens, not how it is built.
        3. xaml_sample_values lists what a view shows from generated data and writes better values for it into the project's wpfstudio.samples.json. Invent them; never use real people's data.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new UsageTools(host, studio));
}

internal sealed class UsageTools(IUsageHost host, IStudioHost studio)
{
    private const int MaximumRows = 100, MaximumNarration = 1000;
    private const string WidthText = "The width the view is shown at, 32 to 2048. Omit both for the size of the last video, or the view's own.";
    private const string HeightText = "The height the view is shown at, 32 to 2048. Choose one that leaves little empty space.";

    /// <summary>The settings the render arguments stand for, or null when they are the usual ones.</summary>
    internal static PreviewSampleSettings? Sample(PreviewSampleState? state, int? items, int? seed)
    {
        if (items is < 0 or > PreviewSampleSettings.MaximumItemCount) throw new McpException($"items must be between 0 and {PreviewSampleSettings.MaximumItemCount}.");
        if (seed is < 0 or > PreviewSampleSettings.MaximumSeed) throw new McpException($"seed must be between 0 and {PreviewSampleSettings.MaximumSeed}.");
        return state is null && items is null && seed is null ? null : new(state ?? PreviewSampleState.Typical, seed ?? 0, items);
    }

    [McpServerTool(Name = "xaml_usage_describe", Title = "What can be used in a control", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(XamlUsageDescription))]
    [Description("Shows a view, or a control of its project, and lists what a usage video can do with it: the parts that can be clicked, typed into or selected in, with the names to call them by, the control's own properties, the properties of its data, the voices installed, and the script and page made for it before. Attaches a picture of it. Use it before xaml_usage_video.")]
    public async Task<CallToolResult> Describe(
        [Description("A .xaml file: a full path, or one relative to the folder of the open solution. For a control, any .xaml file of its project.")] string path,
        [Description("A control of that project by its class name, with or without the namespace, when it is a control and not the view that is documented; the result lists them.")] string? control = null,
        [Description("How the control is written, such as <c:RatingBar Value=\"3\" />. The prefix c stands for its namespace. Omit for the script's own, or the control without properties.")] string? markup = null,
        [Description(WidthText)] int? width = null,
        [Description(HeightText)] int? height = null,
        CancellationToken cancellationToken = default)
    {
        string full = await ToolInput.XamlFileAsync(studio, path, cancellationToken).ConfigureAwait(false);
        var view = await host.DescribeAsync(new(full, Optional(control), Optional(markup), null, Side(width), Side(height)), cancellationToken).ConfigureAwait(false);
        var snapshot = view.Snapshot;
        var description = view.Description;
        string? note = !snapshot.Success
            ? "It could not be drawn: " + (snapshot.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == "Error")?.Message ?? snapshot.Status) + " xaml_preview_render lists every problem of a view."
            : description.Available ? null : description.Error;
        var targets = (description.Targets ?? []).Select(target => new UsageTargetRow(target.Name, target.Type, target.Actions, ToolInput.Clip(target.Text, 200), target.State, target.Options is { Count: > 0 } options ? [.. options.Take(30)] : null)).ToArray();
        if (targets.Length > MaximumRows) note = $"{targets.Length - MaximumRows} more parts are not listed. A step can still name them by x:Name or text.";
        var result = new XamlUsageDescription(view.Name, snapshot.Success, [.. targets.Take(MaximumRows)], Rows(description.Properties), Rows(description.Data), [.. view.Controls.Take(MaximumRows)], view.Voices,
            view.Control, view.Markup, view.Script, File.Exists(view.Files.Page) ? view.Files.Page : null, note);
        return Result(result, snapshot.Success ? snapshot.PngBytes : null);
    }

    [McpServerTool(Name = "xaml_usage_video", Title = "Make a usage video", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(XamlUsageVideo))]
    [McpToolAccess(McpAccess.Control)]
    [Description("Makes a narrated video that shows how a view or control is used, and a page about it. The steps are played in a fresh view with a pointer that moves, clicks and types; the narration is read aloud by a Windows voice on this computer and shown as captions. Writes docs/controls/<name>/ beside the solution: README.md (what was written there outside its marked part stays), the video, captions, a picture of every step and usage.json, the script. Attaches one picture with the end of every step, in order: look at it, and make the video again when a step failed or does not show what is said. Takes about as long as the video lasts. The user's own designer and mouse are not affected.")]
    public async Task<CallToolResult> Make(
        [Description("A .xaml file: a full path, or one relative to the folder of the open solution. For a control, any .xaml file of its project.")] string path,
        [Description("The steps in order, 4 to 10 for most controls and 60 at most. Omit to make the video from the script as it is kept, for example after the control changed.")] IReadOnlyList<UsageStepInput>? steps = null,
        [Description("The title of the video and the page: what the control is called or what is done, in a few words.")] string? title = null,
        [Description("What the control is for and when to use it, as Markdown; the first text of the page.")] string? summary = null,
        [Description("What the control's properties do, for the table on the page. The control's own properties are all listed; one without a description shows only its type and value.")] IReadOnlyList<UsagePropertyInput>? properties = null,
        [Description("A control of the project by its class name, when it is a control and not the view that is documented.")] string? control = null,
        [Description("How the control is written, such as <c:RatingBar Value=\"3\" />.")] string? markup = null,
        [Description("A voice from xaml_usage_describe, or none. Omit for the one Windows is set to.")] string? voice = null,
        [Description("Show what is said in the picture. On by default.")] bool? captions = null,
        [Description("A dark background behind the view.")] bool? dark = null,
        [Description("The situation generated sample data shows: typical (the default), empty, many, longText, busy or error.")] PreviewSampleState? state = null,
        [Description("How many items generated lists have, 0 to 500.")] int? items = null,
        [Description(WidthText)] int? width = null,
        [Description(HeightText)] int? height = null,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (steps is { Count: 0 or > PreviewDemoRequest.MaximumSteps }) throw new McpException($"A video has 1 to {PreviewDemoRequest.MaximumSteps} steps.");
        var played = steps?.Select((step, index) => Step(step, index + 1)).ToArray();
        var sample = Sample(state, items, null);
        string full = await ToolInput.XamlFileAsync(studio, path, cancellationToken).ConfigureAwait(false);
        string? reader = voice?.Trim() is not { Length: > 0 } name ? null : name.Equals("none", StringComparison.OrdinalIgnoreCase) ? "" : name;
        var edit = new UsageEdit(Optional(title), Optional(summary), played, reader, captions, dark, properties is null ? null : [.. properties.Select(property => new UsagePropertyNote(property.Name, property.Description))]);
        var made = await host.MakeAsync(new(full, Optional(control), Optional(markup), sample, Side(width), Side(height)), edit, progress is null ? null : new Relay(progress), cancellationToken).ConfigureAwait(false);

        int failed = made.Results.Count(result => result.Problem is not null);
        string? note = failed > 0 ? "Steps with a problem were not done: correct their target or value, and make the video again." : null;
        if (made.VoiceProblem is { } silent) note = (note is null ? "" : note + " ") + "The video has captions but no voice: " + silent;
        byte[]? sheet = made.Sheet is { Length: <= WpfTools.MaximumImageBytes } picture ? picture : null;
        return Result(new XamlUsageVideo(made.Files.Page, made.Files.Video, made.Files.Script, Math.Round(made.Seconds, 1), failed,
            [.. made.Results.Select((result, index) => new UsageStepRow(index + 1, Math.Round(result.Start, 1), Math.Round(result.End, 1), index < made.Script.Steps.Count ? Optional(made.Script.Steps[index].Narration) : null, result.Problem))],
            sheet is not null, note), sheet);
    }

    [McpServerTool(Name = "xaml_sample_values", Title = "Sample data of a view", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Lists the members a view shows from generated sample data, with their types and the values they have now, and writes better values for them. Without values it only lists. Values are kept in the project's wpfstudio.samples.json, which the designer and every preview use; members not passed keep theirs. A view whose data comes from a scenario, a design data file or its own design-time view model shows no generated members.")]
    public async Task<XamlSampleValues> SampleValues(
        [Description("A .xaml file: a full path, or one relative to the folder of the open solution.")] string path,
        [Description("The members to write values for. Give text as it is typed in code without quotes, dates as 2026-03-14, true or false, and an enumeration's member name.")] IReadOnlyList<SampleValuesInput>? values = null,
        CancellationToken cancellationToken = default)
    {
        string full = await ToolInput.XamlFileAsync(studio, path, cancellationToken).ConfigureAwait(false);
        if (values?.FirstOrDefault(value => string.IsNullOrWhiteSpace(value.Member) || value.Values is null) is not null) throw new McpException("Every entry of values needs a member and its values.");
        var result = await host.SampleValuesAsync(full, values is { Count: > 0 } ? [.. values.Select(value => new PreviewSampleValue(value.Member.Trim(), value.Values))] : null, cancellationToken).ConfigureAwait(false);
        // A name nothing answers to would be kept in the file without ever being shown.
        string[] unused = [.. (values ?? []).Select(value => value.Member.Trim()).Where(name => !result.Members.Any(member => name.Equals(member.Key, StringComparison.OrdinalIgnoreCase) || name.Equals(member.Name, StringComparison.OrdinalIgnoreCase)))];
        string? note = result.Warning ?? (result.Members.Count == 0 ? "The view shows no generated data: it binds to nothing, its project is not built, or its data comes from elsewhere. xaml_preview_render says which."
            : unused.Length > 0 ? $"This view shows no {string.Join(", ", unused)}. The values are in the file for other views; if they were meant for this one, use the names listed and remove these with an empty list." : null);
        return new(result.File, [.. result.Members.Take(MaximumRows * 2).Select(member => new SampleMemberRow(member.Key, member.Type, [.. member.Values.Select(value => ToolInput.Clip(value, 200) ?? "")], member.IsCustom))], note);
    }

    private static PreviewDemoStep Step(UsageStepInput step, int number)
    {
        string narration = step.Narration?.Trim() ?? "";
        if (narration.Length > MaximumNarration) throw new McpException($"The narration of step {number} is longer than {MaximumNarration} characters. Divide the step.");
        if (step.Action != PreviewDemoAction.Show && string.IsNullOrWhiteSpace(step.Target)) throw new McpException($"Step {number} needs a target: the name of the part of the view it is done to, from xaml_usage_describe.");
        if (step.Action == PreviewDemoAction.Set && string.IsNullOrWhiteSpace(step.Property)) throw new McpException($"Step {number} sets a property, so it needs the property's name.");
        return new(narration, step.Action, Optional(step.Target), Optional(step.Property), step.Value, Math.Clamp(step.Hold, 0, 60));
    }

    private static double? Side(int? length) => length is < WpfTools.MinimumSize or > WpfTools.MaximumSize
        ? throw new McpException($"width and height must be between {WpfTools.MinimumSize} and {WpfTools.MaximumSize}.") : length;

    private static string? Optional(string? text) => text?.Trim() is { Length: > 0 } value ? value : null;

    private static UsagePropertyRow[] Rows(IReadOnlyList<PreviewDemoProperty>? properties) =>
        [.. (properties ?? []).Take(MaximumRows).Select(property => new UsagePropertyRow(property.Name, property.Type, ToolInput.Clip(property.Value, 200), property.Options is { Count: > 0 } options ? [.. options.Take(30)] : null))];

    private static CallToolResult Result<T>(T result, byte[]? png)
    {
        var structured = JsonSerializer.SerializeToElement(result, StudioMcpTools.SerializerOptions);
        List<ContentBlock> content = [new TextContentBlock { Text = structured.GetRawText() }];
        if (png is { Length: > 0 and <= WpfTools.MaximumImageBytes }) content.Add(ImageContentBlock.FromBytes(png, "image/png"));
        return new CallToolResult { Content = content, StructuredContent = structured };
    }

    /// <summary>Tells the client each step once. A plain relay, since Progress&lt;T&gt; may deliver out of order.</summary>
    private sealed class Relay(IProgress<ProgressNotificationValue> progress) : IProgress<PreviewDemoStatus>
    {
        private int _step = -1;

        public void Report(PreviewDemoStatus value)
        {
            if (value.Steps == 0 || value.Step <= _step) return;
            _step = value.Step;
            progress.Report(new() { Progress = value.Step, Total = value.Steps, Message = value.Step == 0 ? "Recording" : $"Step {value.Step} of {value.Steps}" });
        }
    }
}
