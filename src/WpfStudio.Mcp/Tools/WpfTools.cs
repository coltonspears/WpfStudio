using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Mcp.Tools;

/// <summary>Source renders the markup with the project's built types; compiled activates the built view, code-behind included.</summary>
public enum XamlPreviewMode { Source, Compiled }

/// <summary>What a XAML diagnostic is about, from its rule.</summary>
public enum XamlDiagnosticCategory { Binding, Resource, Accessibility, Unused, Syntax, Other }

/// <param name="Path">A .xaml file inside the open solution's folder.</param>
/// <param name="SizeToRoot">Size the image from the root element's Width and Height (d:DesignWidth and d:DesignHeight included); Width and Height are the fallback.</param>
/// <param name="Scenario">A scenario of the project's wpfstudio.preview.json by name, or null for the default.</param>
/// <param name="Sample">The situation and the number of items of generated sample data; null for the typical one.</param>
public sealed record WpfRenderCall(string Path, double Width, double Height, bool SizeToRoot, string? Scenario, XamlPreviewMode Mode, PreviewSampleSettings? Sample = null);

/// <param name="FromEditor">The text rendered was the editor's, unsaved edits included; otherwise the file on disk.</param>
/// <param name="Description">What the preview loaded, in a few words: framework controls only, the built assembly, or the compiled view.</param>
/// <param name="Scenarios">The scenarios the project declares for this view, by name.</param>
public sealed record WpfRender(PreviewSnapshot Snapshot, bool FromEditor, bool Unsaved, string Description, IReadOnlyList<string> Scenarios);

/// <summary>The application that runs under Live XAML, as the Live XAML pane describes it.</summary>
/// <param name="Paused">Stopped in the debugger: its UI thread does not answer until it continues.</param>
public sealed record WpfLiveApp(int ProcessId, string Runtime, bool Paused, string Status);

/// <param name="Nodes">The latest snapshot of the application's elements, visual and logical, as the Live XAML pane holds it.</param>
/// <param name="Truncated">Inspection stopped reading the tree at its limit.</param>
public sealed record WpfLiveTree(WpfLiveApp App, IReadOnlyList<InspectionNode> Nodes, bool Truncated, string? Status);

public sealed record WpfLiveElement(WpfLiveApp App, InspectionNode Node, InspectionElement Element);

/// <param name="State">Active, NotObserved (failed before and not seen since) or Resolved (seen healthy again).</param>
public sealed record WpfBindingIssue(string NodeId, string Element, string TargetProperty, string? Path, string? SourceType, string Category, string Explanation,
    string State, int Occurrences, DateTimeOffset LastObserved);

/// <param name="Traces">Binding errors the application's own trace reported, grouped by message.</param>
/// <param name="ScanIncomplete">Not every element's bindings were read, so an issue missing from the list is not proof that it was fixed.</param>
public sealed record WpfLiveBindings(WpfLiveApp App, IReadOnlyList<WpfBindingIssue> Issues, IReadOnlyList<InspectionTrace> Traces, bool ScanIncomplete);

/// <summary>
/// The IDE's XAML preview and its live inspection of a running application. Every member may be called from any thread.
/// None starts or stops the user's application.
/// </summary>
public interface IWpfHost
{
    /// <summary>Renders a view in the IDE's preview process.</summary>
    /// <exception cref="InvalidOperationException">The preview cannot run; the message says why and what to do.</exception>
    Task<WpfRender> RenderAsync(WpfRenderCall call, CancellationToken cancellationToken);
    /// <summary>The latest tree of the application under Live XAML, read again first when <paramref name="refresh"/>. Null when no application is connected.</summary>
    Task<WpfLiveTree?> GetLiveTreeAsync(bool refresh, CancellationToken cancellationToken);
    /// <summary>The properties of one element of the latest tree. Null when no application is connected.</summary>
    /// <exception cref="InvalidOperationException">The element is not in the latest tree, or the application cannot answer now.</exception>
    Task<WpfLiveElement?> InspectLiveAsync(string nodeId, CancellationToken cancellationToken);
    /// <summary>The binding failures Live XAML tracks. Null when no application is connected.</summary>
    Task<WpfLiveBindings?> GetLiveBindingsAsync(bool refresh, CancellationToken cancellationToken);
}

public sealed record XamlPreviewDiagnostic(ProblemSeverity Severity, string Message, int? Line = null, int? Column = null, string? Property = null);

/// <param name="Rendered">The view rendered. When false, the diagnostics say why and no image is attached.</param>
/// <param name="Source">editor: the text open in the IDE, with any unsaved edits. disk: the file as saved.</param>
/// <param name="ImageAttached">The PNG is attached to this result as an image.</param>
/// <param name="Elements">How many elements the rendered view has, its templates' parts included.</param>
/// <param name="Scenario">The scenario applied, when one was.</param>
/// <param name="Scenarios">The scenarios this view can be rendered with, for the scenario argument.</param>
/// <param name="DesignData">Where the data the view shows came from, such as d:DataContext or sample data matched by name.</param>
public sealed record XamlPreviewResult(string Path, bool Rendered, string Source, bool UnsavedEdits, XamlPreviewMode Mode, string Preview,
    bool ImageAttached, int Elements, int Errors, int Warnings, IReadOnlyList<XamlPreviewDiagnostic> Diagnostics, int? PixelWidth = null, int? PixelHeight = null,
    string? Scenario = null, IReadOnlyList<string>? Scenarios = null, string? DesignData = null, string? Note = null);

/// <param name="Rule">The diagnostic's id, such as XAMLBIND001 or WSA001.</param>
public sealed record XamlProblemRow(ProblemSeverity Severity, XamlDiagnosticCategory Category, string Message, string? Rule = null, string? Path = null, int? Line = null, int? Column = null);

public sealed record XamlCategoryCount(XamlDiagnosticCategory Category, int Count);

/// <param name="Total">Rows matching the filters, of which <paramref name="Diagnostics"/> is one page.</param>
/// <param name="Categories">How many matching rows each category has.</param>
/// <param name="AnalysisComplete">False when XAML analysis was still working: rows may be missing or stale, so ask again.</param>
public sealed record XamlDiagnosticsResult(int Total, int Errors, int Warnings, IReadOnlyList<XamlCategoryCount> Categories, IReadOnlyList<XamlProblemRow> Diagnostics,
    bool AnalysisComplete, int? NextOffset = null, string? Source = null, string? Note = null);

/// <param name="Running">An application is connected to Live XAML.</param>
/// <param name="Paused">It is stopped in the debugger; the tree is the last one read before it stopped.</param>
public sealed record LiveAppInfo(bool Running, int? ProcessId = null, string? Runtime = null, bool? Paused = null, string? Status = null);

/// <param name="Depth">0 for the root of this result.</param>
/// <param name="Children">How many children the element has in the tree, shown or not.</param>
/// <param name="Bounds">x,y,width,height in device-independent pixels, relative to its window.</param>
/// <param name="Source">Where the element is declared, as the build recorded it: a file or resource and a line.</param>
public sealed record LiveNodeRow(string Id, int Depth, string Type, string? Name = null, string? ParentId = null, int Children = 0, string? Bounds = null, string? Window = null, string? Source = null);

/// <param name="Total">Elements in the application's tree, of which <paramref name="Nodes"/> are shown.</param>
public sealed record LiveTreeResult(LiveAppInfo App, int Total, IReadOnlyList<LiveNodeRow> Nodes, bool Truncated, string? Note = null);

public sealed record LiveBindingInfo(string? Path, string Status, string? Explanation = null, string? SourceType = null);

/// <param name="ValueSource">Where the value comes from: Local, Style, Template, Inherited, Default and the others WPF names.</param>
/// <param name="Owner">The type that declares an attached property, such as System.Windows.Controls.Grid for Grid.Row.</param>
public sealed record LivePropertyRow(string Name, string Type, string Value, string ValueSource, string? Owner = null, bool? Expression = null, bool? Animated = null, bool? Coerced = null,
    LiveBindingInfo? Binding = null);

/// <param name="Total">Properties matching the filters, of which <paramref name="Properties"/> are shown.</param>
public sealed record LivePropertiesResult(LiveAppInfo App, string? NodeId = null, string? Type = null, string? Name = null, string? DataContextType = null, int Total = 0,
    IReadOnlyList<LivePropertyRow>? Properties = null, bool Truncated = false, string? Note = null);

/// <param name="State">active: failing now. not_observed: failed before and not read since. resolved: read healthy again.</param>
/// <param name="Reason">Why the binding fails, as Live XAML explains it.</param>
public sealed record LiveBindingFailureRow(string NodeId, string Element, string Property, string? Path, string? SourceType, string Category, string Reason, string State, int Occurrences, string LastSeen);

public sealed record LiveTraceRow(string Message, int Count, string Last);

/// <param name="Traces">The latest binding errors the application's own trace output reported, newest first.</param>
/// <param name="ScanIncomplete">Not every element's bindings were read: a failure missing from the list is not proof that it was fixed.</param>
public sealed record LiveBindingFailuresResult(LiveAppInfo App, int Active, int AwaitingObservation, int Resolved, IReadOnlyList<LiveBindingFailureRow> Failures, IReadOnlyList<LiveTraceRow> Traces,
    bool ScanIncomplete, int? NextOffset = null, string? Note = null);

/// <summary>Seeing a WPF view: rendering it, its XAML problems, and the elements, properties and bindings of the running application.</summary>
public sealed class WpfToolProvider(IWpfHost host, IProblemsHost problems, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "wpf";
    public string Title => "WPF views";
    public string Summary => "Render a XAML view to an image, list its XAML problems, and read the elements, properties and binding failures of the app running under Live XAML.";
    public string Instructions =>
        """
        Use these to check a WPF view you changed instead of guessing how it looks.
        1. After editing a .xaml file, xaml_diagnostics lists its binding, resource, accessibility and markup problems without a build.
        2. xaml_preview_render renders the view as the IDE's designer does and attaches the image: look at it, also with state empty, longText and error when it shows lists or input. The preview runs the markup with the project's last build, so after changing C# types the view uses, build first (build_run) or the preview shows the old types. Pass a scenario to render it with the sample data the project declares.
        3. When the user runs the application under Live XAML (Debug > Run with XAML inspection), live_visual_tree shows its real element tree, live_property one element's property values and where each comes from, and live_binding_failures the bindings that fail at run time. These tools only read: they never start, stop or change the application, so ask the user to start it when they say none runs.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new WpfTools(host, problems, studio));
}

internal sealed class WpfTools(IWpfHost host, IProblemsHost problems, IStudioHost studio)
{
    internal const int MinimumSize = 32, MaximumSize = 2048;
    /// <summary>A PNG larger than this is left out: a model reads images as tokens, and a client may refuse a large message.</summary>
    internal const int MaximumImageBytes = 3 * 1024 * 1024;
    internal const string NoLiveApp = "No app is running under Live XAML. These tools never start one: ask the user to start it with Debug > Run with XAML inspection (or Debug with XAML inspection), then call again.";

    [McpServerTool(Name = "xaml_preview_render", Title = "Render a XAML view", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(XamlPreviewResult))]
    [Description("Renders a .xaml view (a window, page, user control or resource dictionary's view) in the IDE's isolated preview process, as the designer does, and returns the image as a PNG attached to the result, with the render's errors and warnings. The text rendered is the editor's when the file is open there, unsaved edits included. Source mode (the default) loads the markup with the project's last built assembly for its own types; compiled mode activates the built view with its code-behind, so it shows the last build, not unsaved edits. Without width and height the view is sized from its root's Width/Height or d:DesignWidth/d:DesignHeight, else 960 by 640. The user's own designer is not affected.")]
    public async Task<CallToolResult> Render(
        [Description("A .xaml file: a full path, or one relative to the folder of the open solution.")] string path,
        [Description("Width of the image in pixels, 32 to 2048.")] int? width = null,
        [Description("Height of the image in pixels, 32 to 2048.")] int? height = null,
        [Description("A scenario from the project's wpfstudio.preview.json, by name; the result lists the ones there are. Omit for the default.")] string? scenario = null,
        [Description("source (the default) or compiled.")] XamlPreviewMode mode = XamlPreviewMode.Source,
        [Description("The situation generated sample data shows, in source mode: typical (the default), empty (no items, no text), many (long lists), longText, busy (loading) or error (validation and error messages).")] PreviewSampleState? state = null,
        [Description("How many items generated lists have, 0 to 500. Omit for the state's own number.")] int? items = null,
        [Description("Another number gives other generated values; the same one gives the same again.")] int? seed = null,
        CancellationToken cancellationToken = default)
    {
        if (width is < MinimumSize or > MaximumSize || height is < MinimumSize or > MaximumSize)
            throw new McpException($"width and height must be between {MinimumSize} and {MaximumSize} pixels.");
        var sample = UsageTools.Sample(state, items, seed);
        if (sample is not null && mode == XamlPreviewMode.Compiled) throw new McpException("Compiled mode shows the view's own data, so state, items and seed need source mode.");
        string full = await ToolInput.XamlFileAsync(studio, path, cancellationToken).ConfigureAwait(false);
        var render = await host.RenderAsync(new(full, width ?? 960, height ?? 640, width is null && height is null, string.IsNullOrWhiteSpace(scenario) ? null : scenario.Trim(), mode, sample), cancellationToken).ConfigureAwait(false);
        var (result, image) = Describe(full, mode, render);
        var structured = JsonSerializer.SerializeToElement(result, StudioMcpTools.SerializerOptions);
        List<ContentBlock> content = [new TextContentBlock { Text = structured.GetRawText() }];
        if (image is not null) content.Add(ImageContentBlock.FromBytes(image, "image/png"));
        return new CallToolResult { Content = content, StructuredContent = structured };
    }

    /// <summary>The result a model reads, and the image when it is within bounds.</summary>
    internal static (XamlPreviewResult Result, byte[]? Image) Describe(string path, XamlPreviewMode mode, WpfRender render)
    {
        var snapshot = render.Snapshot;
        var diagnostics = snapshot.Diagnostics.Distinct().ToArray();
        var rows = diagnostics.OrderBy(d => (int)ToolInput.Severity(d.Severity)).ThenBy(d => d.Line ?? int.MaxValue).Take(50)
            .Select(d => new XamlPreviewDiagnostic(ToolInput.Severity(d.Severity), ToolInput.Clip(d.Message, 1000) ?? "", d.Line, d.Column, d.Property)).ToArray();
        byte[]? image = snapshot.Success && snapshot.PngBytes is { Length: > 0 } png ? png : null;
        string? note = null;
        if (image is not null && (image.Length > MaximumImageBytes || snapshot.PixelWidth > MaximumSize || snapshot.PixelHeight > MaximumSize))
        {
            note = $"The image ({snapshot.PixelWidth} by {snapshot.PixelHeight} pixels, {image.Length / 1024:N0} KB) is too large to attach. Pass a smaller width and height.";
            image = null;
        }
        else if (!snapshot.Success)
            note = (snapshot.Status is { Length: > 0 } status ? status + " " : "") + "The view did not render. Fix the errors listed, then render again; xaml_diagnostics lists the file's other problems.";
        else if (image is null) note = "The preview rendered without producing an image.";
        if (diagnostics.Length > rows.Length) note = (note is null ? "" : note + " ") + $"{diagnostics.Length - rows.Length} more diagnostics are not shown.";
        string? designData = snapshot.DesignData is { Count: > 0 } sources
            ? string.Join("; ", sources.Take(5).Select(source => ToolInput.Clip(source.Summary, 200))) : null;
        var result = new XamlPreviewResult(path, snapshot.Success, render.FromEditor ? "editor" : "disk", render.Unsaved, mode, render.Description,
            image is not null, snapshot.Nodes.Count,
            diagnostics.Count(d => ToolInput.Severity(d.Severity) == ProblemSeverity.Error), diagnostics.Count(d => ToolInput.Severity(d.Severity) == ProblemSeverity.Warning), rows,
            image is null ? null : snapshot.PixelWidth, image is null ? null : snapshot.PixelHeight, snapshot.Scenario?.Configuration.Name, render.Scenarios.Count > 0 ? [.. render.Scenarios.Take(50)] : null, designData, note);
        return (result, image);
    }

    [McpServerTool(Name = "xaml_diagnostics", Title = "XAML problems", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the problems the IDE's XAML analysis finds, without a build: binding paths that do not exist on the DataContext, resources that cannot be resolved, accessibility findings (controls without a name, low contrast), unused namespace aliases and markup errors, each with file, line, rule and category. For one .xaml file it analyses the file now (the editor's text when it is open); for a folder, or with no path, it lists what the IDE holds for the whole solution. Errors first; filter and page for more.")]
    public async Task<XamlDiagnosticsResult> Diagnostics(
        [Description("A .xaml file, or a folder to list the XAML files below it: a full path, or one relative to the folder of the open solution. Omit for the whole solution.")] string? path = null,
        [Description("Only rows of this category: binding, resource, accessibility, unused, syntax or other.")] XamlDiagnosticCategory? category = null,
        [Description("Only rows of this severity: error, warning or info.")] ProblemSeverity? severity = null,
        [Description("Skip this many rows; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many rows, 1 to 200.")] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        string? full = string.IsNullOrWhiteSpace(path) ? null : await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<WorkspaceDiagnostic> found;
        bool complete = true;
        string? source = null, status = null;
        if (full is not null && !Directory.Exists(full))
        {
            if (!IsXaml(full)) throw new McpException($"{Path.GetFileName(full)} is not a XAML file. Pass a .xaml file or a folder; for C# use code_diagnostics.");
            if (!File.Exists(full)) throw new McpException($"There is no file at {full}.");
            var file = await problems.AnalyzeFileAsync(full, cancellationToken).ConfigureAwait(false);
            found = [.. file.Diagnostics.Select(d => string.IsNullOrEmpty(d.Path) ? d with { Path = full } : d)];
            source = file.FromEditor ? "editor" : "disk";
            status = file.Status;
        }
        else
        {
            var all = await problems.GetProblemsAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            found = [.. all.Problems.Select(p => p.Diagnostic).Where(d => IsXaml(d.Path) && (full is null || ToolInput.IsAtOrUnder(d.Path, full)))];
            complete = all.AnalysisComplete;
            status = all.AnalysisComplete ? null : $"XAML analysis was still working ({all.Pending ?? "analysing"}), so rows may be missing or out of date. Call again in a moment.";
        }
        var matching = ToolInput.MostSevereFirst(found.Distinct().Where(d =>
            (category is null || Category(d.Id) == category) && (severity is null || ToolInput.Severity(d.Severity) == severity)), d => d).ToArray();
        var (page, next) = ToolInput.Page(matching, offset, limit, 200);
        string? note = status
            ?? (matching.Length > 0 ? null
            : category is not null || severity is not null ? "Nothing matches these filters."
            : "XAML analysis finds no problem here. A build still checks what only the XAML compiler sees.");
        return new(matching.Length, matching.Count(d => ToolInput.Severity(d.Severity) == ProblemSeverity.Error), matching.Count(d => ToolInput.Severity(d.Severity) == ProblemSeverity.Warning),
            [.. matching.GroupBy(d => Category(d.Id)).OrderBy(g => g.Key).Select(g => new XamlCategoryCount(g.Key, g.Count()))],
            [.. page.Select(d => new XamlProblemRow(ToolInput.Severity(d.Severity), Category(d.Id), ToolInput.Clip(d.Message, 1000) ?? "", string.IsNullOrEmpty(d.Id) ? null : d.Id,
                string.IsNullOrEmpty(d.Path) ? null : d.Path, d.Line > 0 ? d.Line : null, d.Line > 0 && d.Column > 0 ? d.Column : null))],
            complete, next, source, note);
    }

    /// <summary>The category of a XAML diagnostic, from the rules the IDE's analysis has.</summary>
    internal static XamlDiagnosticCategory Category(string? rule)
    {
        rule ??= "";
        if (rule.StartsWith("XAMLBIND", StringComparison.OrdinalIgnoreCase)) return XamlDiagnosticCategory.Binding;
        if (rule.StartsWith("WSA", StringComparison.OrdinalIgnoreCase)) return XamlDiagnosticCategory.Accessibility;
        if (rule.Equals("XAMLNS001", StringComparison.OrdinalIgnoreCase)) return XamlDiagnosticCategory.Unused;
        if (rule is "XAML002" or "XAML003" or "XAML004" || rule.StartsWith("XAMLRES", StringComparison.OrdinalIgnoreCase)) return XamlDiagnosticCategory.Resource;
        if (rule is "XAML001" || rule.StartsWith("XAMLSYNTAX", StringComparison.OrdinalIgnoreCase) || rule.StartsWith("XAMLSCHEMA", StringComparison.OrdinalIgnoreCase)
            || rule.StartsWith("MC", StringComparison.Ordinal)) return XamlDiagnosticCategory.Syntax;
        return XamlDiagnosticCategory.Other;
    }

    [McpServerTool(Name = "live_visual_tree", Title = "Elements of the running app", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("The element tree of the WPF application the user runs under Live XAML (Debug > Run with XAML inspection): each element's id, type, name, child count, bounds, window and the XAML line it was declared on when known. It reads a fresh snapshot first. Bounded by depth and count: pass an element's id as root to go deeper, or search to find elements by type or name anywhere. Pass an id to live_property for its properties. When no application runs under Live XAML the result says so; this tool never starts one.")]
    public async Task<LiveTreeResult> Tree(
        [Description("Start from this element, by an id from an earlier result. Omit for the windows.")] string? root = null,
        [Description("Levels below the root to include, 1 to 64.")] int depth = 6,
        [Description("At most this many elements, 1 to 1000.")] int maxNodes = 150,
        [Description("Only elements whose type or x:Name contains this text, at any depth below the root.")] string? search = null,
        [Description("The logical tree (elements as declared) instead of the visual tree (elements as drawn, templates' parts included).")] bool logical = false,
        CancellationToken cancellationToken = default)
    {
        if (depth is < 1 or > 64) throw new McpException("depth must be between 1 and 64.");
        if (maxNodes is < 1 or > 1000) throw new McpException("maxNodes must be between 1 and 1000.");
        var tree = await host.GetLiveTreeAsync(refresh: true, cancellationToken).ConfigureAwait(false);
        if (tree is null) return new(new(false), 0, [], false, NoLiveApp);
        return Shape(tree, string.IsNullOrWhiteSpace(root) ? null : root.Trim(), depth, maxNodes, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), logical);
    }

    /// <summary>A bounded part of a flat snapshot, depth first as the tree shows it.</summary>
    internal static LiveTreeResult Shape(WpfLiveTree tree, string? root, int depth, int maxNodes, string? search, bool logical)
    {
        // The logical tree is the elements as declared: a part a template made has a visual parent and no logical one.
        var shown = tree.Nodes.Where(n => logical ? n.LogicalParentId is not null || n.ParentId is null : n.IsVisual).GroupBy(n => n.Id, StringComparer.Ordinal).Select(g => g.First()).ToArray();
        var byId = shown.ToDictionary(n => n.Id, StringComparer.Ordinal);
        string? ParentOf(InspectionNode node) => (logical ? node.LogicalParentId : node.ParentId) is { } parent && parent != node.Id && byId.ContainsKey(parent) ? parent : null;
        var children = new Dictionary<string, List<InspectionNode>>(StringComparer.Ordinal);
        var roots = new List<InspectionNode>();
        foreach (var node in shown)
            if (ParentOf(node) is { } parent) (children.TryGetValue(parent, out var list) ? list : children[parent] = []).Add(node);
            else roots.Add(node);
        IReadOnlyList<InspectionNode> starts = roots;
        if (root is not null)
        {
            if (!byId.TryGetValue(root, out var start))
                throw new McpException($"No element '{root}' is in the {(logical ? "logical" : "visual")} tree of the running app now. Ids come from live_visual_tree; the element may have been removed, or belong to the other tree. Call live_visual_tree without root.");
            starts = [start];
        }

        var rows = new List<LiveNodeRow>();
        bool cut = false;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<(InspectionNode Node, int Depth)>();
        for (int i = starts.Count - 1; i >= 0; i--) stack.Push((starts[i], 0));
        while (stack.Count > 0)
        {
            var (node, level) = stack.Pop();
            if (!visited.Add(node.Id)) continue;
            var below = children.GetValueOrDefault(node.Id) ?? [];
            bool matches = search is null || ShortType(node.Type).Contains(search, StringComparison.OrdinalIgnoreCase) || (node.Name?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);
            if (matches)
            {
                if (rows.Count == maxNodes) { cut = true; break; }
                rows.Add(Row(node, level, below.Count, ParentOf(node)));
            }
            // A search looks at every level; a plain listing stops at the depth asked for.
            if (search is null && level >= depth) continue;
            for (int i = below.Count - 1; i >= 0; i--) stack.Push((below[i], level + 1));
        }
        bool deeper = search is null && rows.Any(r => r.Depth == depth && r.Children > 0);
        string? note = cut ? $"Only the first {rows.Count} elements are shown. Pass the id of one of them as root, a smaller depth, or search, to see the rest."
            : deeper ? $"Elements at depth {depth} have children that are not shown. Pass one's id as root to go deeper."
            : search is not null && rows.Count == 0 ? $"No element's type or name contains '{search}'{(root is null ? "" : " below that root")}."
            : null;
        if (tree.Truncated) note = (note is null ? "" : note + " ") + "Inspection stopped reading the app's tree at its limit, so some elements are missing from it.";
        if (tree.App.Paused) note = (note is null ? "" : note + " ") + "The app is paused in the debugger: this is the tree read before it stopped.";
        return new(App(tree.App), shown.Length, rows, cut, note);
    }

    private static LiveNodeRow Row(InspectionNode node, int depth, int children, string? parent) => new(node.Id, depth, ShortType(node.Type), string.IsNullOrEmpty(node.Name) ? null : node.Name,
        depth == 0 ? parent : null, children,
        node.Bounds is { } b ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round(b.X, 1)},{Math.Round(b.Y, 1)},{Math.Round(b.Width, 1)},{Math.Round(b.Height, 1)}") : null,
        string.IsNullOrEmpty(node.WindowTitle) ? null : ToolInput.Clip(node.WindowTitle, 100),
        node.Source is { } source ? ToolInput.Clip(source.Uri, 300) + ":" + source.Line.ToString(CultureInfo.InvariantCulture) : null);

    [McpServerTool(Name = "live_property", Title = "Properties of a running element", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads the dependency properties of one element of the app running under Live XAML: each value as text, its type, and where the value comes from (Local, Style, Template, Inherited, Default...), with the binding's path and status for bound properties. By default only properties whose value is not the default are listed. It only reads: nothing is changed in the app.")]
    public async Task<LivePropertiesResult> Property(
        [Description("The element's id, from live_visual_tree or live_binding_failures.")] string nodeId,
        [Description("Only properties whose name contains this text, such as Margin or Background.")] string? name = null,
        [Description("Also list properties that have their default value.")] bool includeDefaults = false,
        [Description("At most this many properties, 1 to 300.")] int limit = 60,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(nodeId)) throw new McpException("Give the nodeId of an element, from live_visual_tree.");
        if (limit is < 1 or > 300) throw new McpException("limit must be between 1 and 300.");
        var live = await host.InspectLiveAsync(nodeId.Trim(), cancellationToken).ConfigureAwait(false);
        if (live is null) return new(new(false), Note: NoLiveApp);
        return Properties(live, string.IsNullOrWhiteSpace(name) ? null : name.Trim(), includeDefaults, limit);
    }

    internal static LivePropertiesResult Properties(WpfLiveElement live, string? name, bool includeDefaults, int limit)
    {
        var element = live.Element;
        if (!element.Available)
            return new(App(live.App), live.Node.Id, ShortType(live.Node.Type), live.Node.Name, Note: (element.Status ?? "The element is no longer in the app.") + " Call live_visual_tree for the current elements.");
        var matching = element.Properties.Where(p =>
            (includeDefaults || p.Binding is not null || !p.ValueSource.Equals("Default", StringComparison.OrdinalIgnoreCase))
            && (name is null || p.Name.Contains(name, StringComparison.OrdinalIgnoreCase))).ToArray();
        // Bound properties first: they are what a binding failure or a wrong value is usually about.
        var rows = matching.OrderBy(p => p.Binding is null).ThenBy(p => p.Name, StringComparer.Ordinal).Take(limit).Select(p => new LivePropertyRow(p.Name, ShortType(p.Type),
            ToolInput.Clip(p.IsNull ? "null" : p.Value, 300) ?? "", p.ValueSource,
            p.Name.Contains('.') && p.OwnerType.Length > 0 ? p.OwnerType : null,
            p.IsExpression ? true : null, p.IsAnimated ? true : null, p.IsCoerced ? true : null,
            p.Binding is { } binding ? new(binding.Path, binding.Status, binding.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) ? null : ToolInput.Clip(binding.Explanation, 500), binding.ResolvedSourceType ?? binding.SourceType) : null)).ToArray();
        string? note = rows.Length < matching.Length ? $"{matching.Length - rows.Length} more properties are not shown. Pass name to narrow, or a larger limit."
            : matching.Length == 0 ? name is not null ? $"No {(includeDefaults ? "" : "non-default ")}property's name contains '{name}'." : "Every property has its default value. Pass includeDefaults to list them."
            : null;
        if (element.Status is { Length: > 0 } status) note = (note is null ? "" : note + " ") + ToolInput.Clip(status, 500);
        return new(App(live.App), live.Node.Id, ShortType(live.Node.Type), string.IsNullOrEmpty(live.Node.Name) ? null : live.Node.Name, element.DataContextType, matching.Length, rows, rows.Length < matching.Length, note);
    }

    [McpServerTool(Name = "live_binding_failures", Title = "Binding failures of the running app", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("The data bindings that fail in the app running under Live XAML: for each, the element (with its id for live_property), the target property, the binding path, the source type it was evaluated against and why it fails, such as a path the source type does not have. It reads a fresh snapshot first. Failures stay listed after they stop being seen until a healthy read proves them fixed, so state says which are active now. Also lists the latest binding errors from the app's own trace output.")]
    public async Task<LiveBindingFailuresResult> BindingFailures(
        [Description("Also list failures that were read healthy again since.")] bool includeResolved = false,
        [Description("Skip this many failures; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many failures, 1 to 200.")] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var bindings = await host.GetLiveBindingsAsync(refresh: true, cancellationToken).ConfigureAwait(false);
        if (bindings is null) return new(new(false), 0, 0, 0, [], [], false, Note: NoLiveApp);
        return Failures(bindings, includeResolved, offset, limit);
    }

    internal static LiveBindingFailuresResult Failures(WpfLiveBindings bindings, bool includeResolved, int offset, int limit)
    {
        static int Rank(string state) => state switch { "Active" => 0, "NotObserved" => 1, _ => 2 };
        var listed = bindings.Issues.Where(i => includeResolved || i.State != "Resolved").OrderBy(i => Rank(i.State)).ThenByDescending(i => i.LastObserved).ToArray();
        var (page, next) = ToolInput.Page(listed, offset, limit, 200);
        var rows = page.Select(i => new LiveBindingFailureRow(i.NodeId, ToolInput.Clip(i.Element, 200) ?? "", i.TargetProperty, i.Path, i.SourceType, i.Category, ToolInput.Clip(i.Explanation, 500) ?? "",
            i.State switch { "Active" => "active", "NotObserved" => "not_observed", "Resolved" => "resolved", _ => i.State.ToLowerInvariant() }, i.Occurrences, ToolInput.Time(i.LastObserved))).ToArray();
        var traces = bindings.Traces.OrderByDescending(t => t.Timestamp).Take(10).Select(t => new LiveTraceRow(ToolInput.Clip(t.Message, 500) ?? "", t.Count, ToolInput.Time(t.Timestamp))).ToArray();
        int active = bindings.Issues.Count(i => i.State == "Active"), waiting = bindings.Issues.Count(i => i.State == "NotObserved"), resolved = bindings.Issues.Count(i => i.State == "Resolved");
        string? note = listed.Length == 0
            ? bindings.ScanIncomplete ? "No binding failure was read, but not every element's bindings were: the scan was incomplete." : "No binding fails in the elements Live XAML read."
            : bindings.ScanIncomplete ? "Not every element's bindings were read, so a failure that is not active may still fail where the scan did not reach." : null;
        if (bindings.App.Paused) note = (note is null ? "" : note + " ") + "The app is paused in the debugger: this is what was read before it stopped.";
        return new(App(bindings.App), active, waiting, resolved, rows, traces, bindings.ScanIncomplete, next, note);
    }

    private static LiveAppInfo App(WpfLiveApp app) => new(true, app.ProcessId, app.Runtime, app.Paused ? true : null, ToolInput.Clip(app.Status, 300));

    /// <summary>A class name without its namespace, as XAML writes it; generic arguments keep theirs.</summary>
    internal static string ShortType(string type)
    {
        int generic = type.IndexOfAny(['`', '[', '<']);
        string head = generic < 0 ? type : type[..generic];
        int dot = head.LastIndexOf('.');
        return dot < 0 ? type : type[(dot + 1)..];
    }

    private static bool IsXaml(string? path) => ToolInput.IsXaml(path);
}
