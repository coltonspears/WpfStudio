using System.Collections;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Testing;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Agents;

namespace WpfStudio.App.ViewModels;

/// <summary>The shell as the Agents pane's host, and the gestures that hand an agent what the user is looking at.</summary>
public sealed partial class ShellViewModel : ICodingAgentHost, IDesignerAgentHost
{
    /// <summary>The Agents pane: coding agents running in terminal tabs.</summary>
    public CodingAgentsViewModel CodingAgents => Features.CodingAgents;

    string? ICodingAgentHost.AgentWorkspaceFolder => Workspace is null ? null : WorkspaceRoot;
    AgentFileContext? ICodingAgentHost.AgentFile => AgentFileOf(CurrentEditor);

    async Task<int> ICodingAgentHost.SaveForAgentAsync()
    {
        var unsaved = Documents.Count(document => document.State.IsDirty || document.State.DiskHash == null);
        if (unsaved == 0) return 0;
        return await SaveAllDocumentsAsync() ? unsaved : -1;
    }

    void ICodingAgentHost.ShowAgents() => ToolRequested?.Invoke(Workbenches.Agents);
    Task ICodingAgentHost.OpenFileAsync(string path) => OpenDocumentAsync(path);
    void ICodingAgentHost.OpenAgentSettings() => OpenSettingsCommand.ExecuteAsync(AgentsPage).Forget(ReportBackgroundFault);

    /// <summary>The editor's file with the lines its selection covers; null for an editor without a file on disk to name.</summary>
    private static AgentFileContext? AgentFileOf(EditorViewModel? editor)
    {
        if (editor is null || string.IsNullOrEmpty(editor.State.Path)) return null;
        if (editor.SelectionLength <= 0) return new(editor.State.Path, 0, 0);
        var (start, end) = AgentPrompts.Lines(editor.State.Content, editor.SelectionStart, editor.SelectionLength);
        return new(editor.State.Path, start, end);
    }

    [RelayCommand] private Task OpenAgentsAsync() => GuardAsync(async () => { ToolRequested?.Invoke(Workbenches.Agents); await CodingAgents.InitializeAsync(); });

    /// <summary>Types a reference to the current file, with the selected lines, into the agent's prompt.</summary>
    [RelayCommand] private Task SendToAgentAsync() => GuardAsync(async () =>
    {
        if (AgentFileOf(CurrentEditor) is not { } file) { Status = "Open a file to send it to an agent"; return; }
        await CodingAgents.SendFileAsync(file);
    });

    /// <summary>Asks the agent to fix the problems selected in the Problems pane, or the one problem given.</summary>
    [RelayCommand] private Task AskAgentAboutProblemsAsync(object? selection) => GuardAsync(async () =>
    {
        WorkspaceDiagnostic[] chosen = selection switch
        {
            WorkspaceDiagnostic one => [one],
            IEnumerable many => [.. many.OfType<WorkspaceDiagnostic>()],
            _ => Problems.Selected is { } selected ? [selected] : []
        };
        var problems = chosen.Select(diagnostic => new AgentProblem(diagnostic.Severity, diagnostic.Id, diagnostic.Message, diagnostic.Path ?? "", diagnostic.Line)).ToArray();
        if (problems.Length == 0) { Status = "Select one or more problems first"; return; }
        var folder = Workspace is null ? null : WorkspaceRoot;
        await CodingAgents.HandOverAsync(_ => AgentPrompts.Problems(problems, folder));
    });

    /// <summary>Asks the agent why the selected test failed, with its message and the top of its stack trace.</summary>
    [RelayCommand(CanExecute = nameof(CanAskAgentAboutTest))] private Task AskAgentAboutTestAsync(TestDetails? details) => GuardAsync(async () =>
    {
        details ??= Tests.Details;
        if (details is not { Failed: true }) { Status = "Select a failed test first"; return; }
        await CodingAgents.HandOverAsync(_ => AgentPrompts.TestFailure(details.FullName, details.Message, details.StackTrace));
    });
    Task IDesignerAgentHost.AskAgentForSampleDataAsync(string viewPath) => GuardAsync(() =>
    {
        var folder = Workspace is null ? null : WorkspaceRoot;
        return CodingAgents.HandOverAsync(agent => AgentPrompts.SampleData(AgentPrompts.FileReference(agent.Files, folder, viewPath)));
    });

    private static bool CanAskAgentAboutTest(TestDetails? details) => details is null || details.Failed;

    private IEnumerable<PaletteEntry> CodingAgentCommands()
    {
        yield return Command("Agents", "New agent session", CodingAgents.NewSessionCommand, icon: "Chat", detail: "Start " + (CodingAgents.DefaultAgent?.Name ?? "the default agent") + " in the solution's folder");
        yield return Command("Agents", "Agent history", CodingAgents.ShowHistoryCommand, icon: "Clock", detail: "Resume, read or share earlier conversations with Claude Code, Codex, Cursor and other agents");
        yield return Command("Agents", "Send file to agent", SendToAgentCommand, shortcut: "Ctrl+Shift+A", icon: "Chat", detail: "Type a reference to the file and the selected lines into the agent's prompt");
        yield return Command("Agents", "Ask the agent to fix the selected problems", AskAgentAboutProblemsCommand, icon: "Warning");
        foreach (var prompt in CodingAgents.QuickPrompts)
            yield return Command("Agents", "Agent: " + prompt.Label, CodingAgents.SendPromptCommand, prompt, icon: "Chat");
        yield return Command("Agents", "Coding agent settings", OpenSettingsCommand, AgentsPage, icon: "Settings", detail: "Default agent, commands and arguments, your own agents");
        yield return Command("Agents", "MCP server settings", OpenSettingsCommand, McpServerPage, icon: "Plug", detail: "Let agents use this IDE's tools: the switch, the address, the token and how to connect a client");
        yield return Command("Agents", "Agent permissions", OpenSettingsCommand, McpAccessPage, icon: "Toggle", detail: "Whether agents may only read, or also control the IDE, save, build, test and start programs");
        yield return Command("Agents", "Tools offered to agents", OpenSettingsCommand, McpToolsPage, icon: "Build", detail: "Every tool, what it does and the permission it needs");
        yield return Command("Agents", "Agent activity", OpenSettingsCommand, McpActivityPage, icon: "Clock", detail: "What agents called, how long it took and what failed");
    }
}
