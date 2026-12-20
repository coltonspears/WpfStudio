using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Core.UiTestRecord;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Mcp.Tools;

/// <summary>A recording as the IDE holds it: the steps in order, with checks the user added.</summary>
/// <param name="CapReached">The application stopped recording steps at its limit.</param>
public sealed record UiTestRecordSnapshot(bool IsRecording, IReadOnlyList<UiTestRecordStep> Steps, bool CapReached = false, string? Status = null);

/// <summary>Where a generated test would go and what it starts: the defaults Record UI test… shows.</summary>
/// <param name="Project">The test project's name; null when the solution has none, and the namespace and framework are defaults.</param>
/// <param name="AppPath">The program the startup project builds.</param>
public sealed record UiTestRecordGenerateContext(string AppPath, string? AppName, string? Project, string Namespace, UiTestRecordTestFramework Framework,
    bool ReferencesFlaUI, bool HasWindowsDesktop);

/// <summary>What the UI test tools need from the IDE. Every member may be called from any thread.</summary>
public interface IUiTestRecordToolHost
{
    /// <summary>
    /// Starts recording in the application WpfStudio inspects, as Record UI test… does. New steps are added after the ones recorded before,
    /// unless <paramref name="clear"/> deletes those first.
    /// </summary>
    /// <exception cref="InvalidOperationException">No application runs with inspection, or it cannot record; the message says which.</exception>
    Task<string> StartAsync(bool clear, CancellationToken cancellationToken);

    /// <summary>Stops the recording and returns every step.</summary>
    /// <exception cref="InvalidOperationException">Nothing is being recorded and nothing was.</exception>
    Task<UiTestRecordSnapshot> StopAsync(CancellationToken cancellationToken);

    /// <summary>The steps so far, while recording or after.</summary>
    Task<UiTestRecordSnapshot> StepsAsync(CancellationToken cancellationToken);

    /// <summary>The app's program and a test project's namespace and framework; <paramref name="testProject"/> null for the first test project.</summary>
    /// <exception cref="InvalidOperationException">Nothing is open, no project builds a program, or no test project has that name.</exception>
    Task<UiTestRecordGenerateContext> GenerateContextAsync(string? testProject, CancellationToken cancellationToken);
}

/// <summary>A step as an agent reads it.</summary>
/// <param name="Number">Its place in the recording, from 1.</param>
/// <param name="Locator">How a test finds the element: "AutomationId SaveButton", "the text 'Save' of a Button".</param>
/// <param name="Strength">strong (AutomationId or x:Name) or weak (a name, text or position, which can match another element or none).</param>
/// <param name="Value">The typed text, selected item, key or a check's expected value. A password step has none: its test reads the environment variable named in <paramref name="Variable"/>.</param>
/// <param name="Source">Where the element is written in XAML, when WPF knows: file and line.</param>
public sealed record UiTestRecordStepRow(int Number, string Kind, string Description, string Locator, string Strength, string? Value = null,
    string? Variable = null, string? Window = null, string? Source = null, string? Note = null);

/// <param name="Total">Steps in the recording; <paramref name="Items"/> holds those from offset on.</param>
/// <param name="WeakSteps">Steps whose element a test finds by its text or position.</param>
public sealed record UiTestRecordStepsResult(bool Recording, int Total, int WeakSteps, IReadOnlyList<UiTestRecordStepRow> Items, int? NextOffset = null,
    bool CapReached = false, string? Note = null);

/// <param name="Code">The test class, ready to save as a .cs file in a test project. The tool writes no file.</param>
/// <param name="StepsIncluded">Steps written as code; fewer than <paramref name="StepsTotal"/> when the text was cut to fit.</param>
/// <param name="Notes">Steps the test cannot replay, steps left out, and what the test project lacks.</param>
public sealed record UiTestRecordCodeResult(string Code, string FileName, string? Project, string Framework, string Driver, int StepsIncluded, int StepsTotal,
    bool Truncated, IReadOnlyList<string> Notes);

/// <summary>Recording a UI test from the running application, and writing it as test code.</summary>
public sealed class UiTestRecordToolProvider(IUiTestRecordToolHost host) : IMcpToolProvider
{
    public string Id => "uitest";
    public string Title => "UI test recorder";
    public string Summary => "Record clicks, typing, selections and shortcuts in the running WPF app, then get them as an xUnit, NUnit or MSTest test that drives the app through UI Automation.";

    public string Instructions =>
        """
        uitest_record_start starts recording in the app WpfStudio runs with inspection (Debug › Run with inspection, or wpf_tree's app). Then the user, or you through other tools, uses the app; uitest_record_stop ends it and lists the steps.
        uitest_steps lists the steps at any time, with how each finds its element: strong steps use an AutomationId or x:Name, weak ones a text or a position that can break. Suggest an AutomationId for the weak ones.
        uitest_generate returns the steps as a test class for a test project of the solution, written for FlaUI (package FlaUI.UIA3) or System.Windows.Automation. It writes no file: save the code yourself, as a new file.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new UiTestRecordTools(host));
}

internal sealed class UiTestRecordTools(IUiTestRecordToolHost host)
{
    /// <summary>The most steps one answer lists, and the most characters of generated code it returns.</summary>
    public const int MostSteps = 500, DefaultSteps = 100, MostCode = 200_000, DefaultCode = 60_000;

    [McpServerTool(Name = "uitest_record_start", Title = "Start recording a UI test", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Starts recording a UI test in the WPF app WpfStudio runs with inspection. From now on, clicks, typing, list and combo box selections, check boxes, shortcuts (Ctrl, Alt, function keys, Enter, Escape) and windows opening or closing become steps, added after the steps recorded before. Password boxes are recorded as a step that reads an environment variable, never their text. When it is recording already, nothing changes. Fails when no app runs with inspection: start it with Debug › Run with XAML inspection first.")]
    public async Task<Done> Start(
        [Description("true to delete the steps recorded before and start from none; false, the default, keeps them.")] bool clear = false,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return new(await host.StartAsync(clear, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ToolInput.Clip(ex.Message, 2000)!);
        }
    }

    [McpServerTool(Name = "uitest_record_stop", Title = "Stop recording the UI test", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Stops recording and lists the recorded steps, as uitest_steps does: what each did, how a test finds its element and whether that is strong or weak. Typing still under way is finished first. Use uitest_generate to get the steps as a test.")]
    public async Task<UiTestRecordStepsResult> Stop(
        [Description("The most steps to list, 1 to 500; 100 when left out. uitest_steps lists the rest.")] int limit = DefaultSteps,
        CancellationToken cancellationToken = default)
    {
        int most = Limit(limit);
        try
        {
            return Rows(await host.StopAsync(cancellationToken).ConfigureAwait(false), 0, most);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ToolInput.Clip(ex.Message, 2000)!);
        }
    }

    [McpServerTool(Name = "uitest_steps", Title = "List the recorded UI test steps", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the steps of the current UI test recording, while it records or after it stopped: what each did (Click button 'Save', Type 'Ada' into 'NameBox'), how a test finds its element (AutomationId, x:Name, a name or text with the control type, or a position), whether that is strong or weak, and where the element is written in XAML when known. Weak steps break when text or layout changes; an AutomationId on the element makes them strong.")]
    public async Task<UiTestRecordStepsResult> Steps(
        [Description("The first step to list, counted from 0.")] int offset = 0,
        [Description("The most steps to list, 1 to 500; 100 when left out.")] int limit = DefaultSteps,
        CancellationToken cancellationToken = default)
    {
        if (offset < 0) throw new McpException("offset cannot be negative.");
        return Rows(await host.StepsAsync(cancellationToken).ConfigureAwait(false), offset, Limit(limit));
    }

    [McpServerTool(Name = "uitest_generate", Title = "Write the recorded UI test as code", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the recorded steps as a C# test class: it starts the app's program, replays each step through UI Automation with a comment saying what it does, asserts the checks with the test project's framework (xUnit, NUnit or MSTest) and waits by polling with a timeout. It writes no file and changes no project: save the code as a new .cs file in the test project. FlaUI needs the FlaUI.UIA3 package; uiautomation needs a project that targets Windows with UseWPF.")]
    public async Task<UiTestRecordCodeResult> Generate(
        [Description("The test class's name, a C# identifier.")] string className = "RecordedUiTests",
        [Description("The test method's name, a C# identifier.")] string methodName = "ReplaysTheRecording",
        [Description("What drives the app: flaui (package FlaUI.UIA3) or uiautomation (System.Windows.Automation, no package).")] string driver = "flaui",
        [Description("The test project whose namespace and test framework to use, by name; empty for the solution's first test project.")] string? testProject = null,
        [Description("xunit, nunit or mstest; empty for the test project's own.")] string? framework = null,
        [Description("The most characters of code to return, 1,000 to 200,000; 60,000 when left out. Steps are left out from the end to fit, and notes says so; a budget too small for the class without any step is refused with the size it needs.")] int maxCharacters = DefaultCode,
        CancellationToken cancellationToken = default)
    {
        if (UiTestRecordNames.NamesProblem(Clip(className), Clip(methodName)) is { } problem) throw new McpException(problem);
        var chosenDriver = (driver ?? "").Trim().ToLowerInvariant() switch
        {
            "flaui" or "" => UiTestRecordDriver.FlaUI,
            "uiautomation" or "uia" or "system.windows.automation" => UiTestRecordDriver.UiAutomation,
            _ => throw new McpException($"'{ToolInput.Clip(driver, 40)}' is not a driver. Use flaui or uiautomation."),
        };
        UiTestRecordTestFramework? chosenFramework = string.IsNullOrWhiteSpace(framework) ? null : framework.Trim().ToLowerInvariant() switch
        {
            "xunit" => UiTestRecordTestFramework.XUnit,
            "nunit" => UiTestRecordTestFramework.NUnit,
            "mstest" => UiTestRecordTestFramework.MSTest,
            _ => throw new McpException($"'{ToolInput.Clip(framework, 40)}' is not a test framework. Use xunit, nunit or mstest."),
        };
        if (testProject is { Length: > 300 }) throw new McpException("testProject is longer than 300 characters. Pass the project's name.");
        if (maxCharacters is < 1000 or > MostCode) throw new McpException($"maxCharacters must be between 1,000 and {MostCode:N0}.");
        var snapshot = await host.StepsAsync(cancellationToken).ConfigureAwait(false);
        if (snapshot.Steps.Count == 0) throw new McpException("Nothing has been recorded. Start with uitest_record_start, use the app, then stop with uitest_record_stop.");
        UiTestRecordGenerateContext context;
        try
        {
            context = await host.GenerateContextAsync(string.IsNullOrWhiteSpace(testProject) ? null : testProject.Trim(), cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ToolInput.Clip(ex.Message, 2000)!);
        }
        var options = new UiTestRecordCodeOptions(context.Namespace, className, methodName, context.AppPath, chosenDriver, chosenFramework ?? context.Framework,
            context.AppName, maxCharacters);
        UiTestRecordGeneratedCode code;
        try
        {
            code = UiTestRecordCodeGenerator.Generate(snapshot.Steps, options);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ToolInput.Clip(ex.Message, 2000)!);
        }
        var notes = new List<string>(code.Notes.Take(50));
        if (code.Notes.Count > 50) notes.Add($"{code.Notes.Count - 50} more notes are not shown.");
        if (snapshot.IsRecording) notes.Add("The recording is still running: steps recorded after this call are not in the code. Stop it with uitest_record_stop first.");
        if (context.Project is { } project)
        {
            if (chosenDriver == UiTestRecordDriver.FlaUI && !context.ReferencesFlaUI)
                notes.Add($"{project} does not reference {UiTestRecordTestProjects.FlaUIPackage}. Add the package before building the test, or ask for driver uiautomation.");
            if (chosenDriver == UiTestRecordDriver.UiAutomation && !context.HasWindowsDesktop)
                notes.Add($"{project} does not target Windows with UseWPF or UseWindowsForms, which System.Windows.Automation needs.");
        }
        else notes.Add("The solution has no xUnit, NUnit or MSTest project, so the code uses the namespace and framework given or the defaults.");
        return new(code.Text, className + ".cs", context.Project, options.Framework.ToString(), chosenDriver == UiTestRecordDriver.FlaUI ? "flaui" : "uiautomation",
            code.StepsIncluded, code.StepsTotal, code.IsCut, notes);
    }

    private static string? Clip(string? name) => name is { Length: > UiTestRecordNames.MaximumIdentifier + 1 } ? name[..(UiTestRecordNames.MaximumIdentifier + 1)] : name;

    private static int Limit(int limit) => limit is < 1 or > MostSteps ? throw new McpException($"limit must be between 1 and {MostSteps}.") : limit;

    internal static UiTestRecordStepsResult Rows(UiTestRecordSnapshot snapshot, int offset, int limit)
    {
        var (page, next) = ToolInput.Page(snapshot.Steps, offset, limit, MostSteps);
        var rows = page.Select((step, index) => Row(step, offset + index + 1)).ToArray();
        int weak = snapshot.Steps.Count(step => Locates(step) && step.Target.Strength == UiTestRecordStrengths.Weak);
        string? note = snapshot.Steps.Count == 0
            ? snapshot.IsRecording ? "Recording, but nothing has happened in the app yet." : snapshot.Status ?? "Nothing has been recorded."
            : next is { } more ? $"{snapshot.Steps.Count - more} more steps: call uitest_steps with offset {more}."
            : weak > 0 ? $"{weak} steps find their element by text or position. An AutomationId on those elements makes the test sturdier."
            : null;
        if (snapshot.CapReached) note = (note is null ? "" : note + " ") + "The app stopped recording at its limit of steps; later steps are missing.";
        return new(snapshot.IsRecording, snapshot.Steps.Count, weak, rows, next, snapshot.CapReached, note);
    }

    /// <summary>Window steps find a window, not an element, so they are neither strong nor weak.</summary>
    private static bool Locates(UiTestRecordStep step) => step.Kind is not (UiTestRecordKinds.WindowOpened or UiTestRecordKinds.WindowClosed);

    private static UiTestRecordStepRow Row(UiTestRecordStep step, int number) => new(number, step.Kind, UiTestRecordDescriptions.Describe(step),
        Locates(step) ? UiTestRecordDescriptions.Locator(step.Target with { Note = null }) : "the window's title or AutomationId",
        Locates(step) ? step.Target.Strength : "window",
        step.Kind == UiTestRecordKinds.Secret ? null : ToolInput.Clip(step.Value, 2000),
        step.Kind == UiTestRecordKinds.Secret ? step.Variable : null,
        step.Window is null ? null : UiTestRecordDescriptions.WindowLabel(step.Window),
        step.Source is { } source ? $"{source.Uri} line {source.Line}" : null,
        ToolInput.Clip(string.Join(" ", new[] { step.Target.Strength == UiTestRecordStrengths.Weak && Locates(step) ? step.Target.Note : null, step.Note }
            .Where(text => !string.IsNullOrEmpty(text))) is { Length: > 0 } joined ? joined : null, 1000));
}
