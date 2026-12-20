using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Agents;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// One coding agent as Settings › Agents and the pane's dropdown show it: where its program was found, how to get it,
/// and the command and arguments the user may change. <see cref="Agent"/> is what a new session starts.
/// </summary>
public sealed partial class AgentItemViewModel : ObservableObject
{
    private readonly Action<AgentItemViewModel> _changed;
    private bool _loading;

    internal AgentItemViewModel(CodingAgent agent, CodingAgent? builtIn, Action<AgentItemViewModel> changed)
    {
        _changed = changed;
        Agent = agent;
        BuiltIn = builtIn;
        _loading = true;
        try
        {
            Command = agent.Command;
            Arguments = agent.Arguments;
            ToolArguments = agent.ToolArguments;
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>The agent with the user's changes, as a new session starts it.</summary>
    public CodingAgent Agent { get; internal set; }
    /// <summary>The agent as WpfStudio knows it; null for one the user added.</summary>
    public CodingAgent? BuiltIn { get; }
    public string Id => Agent.Id;
    public string Name => Agent.Name;
    public bool IsCustom => BuiltIn is null;
    public string InstallCommand => Agent.InstallCommand;
    public bool HasInstallCommand => InstallCommand.Length > 0;
    public string InstallUrl => Agent.InstallUrl;
    public bool HasInstallUrl => InstallUrl.Length > 0;

    /// <summary>How the agent reaches WpfStudio's tools, in words for the settings page.</summary>
    public string WiringText => Agent.Wiring switch
    {
        AgentToolWiring.ConfigFile => "Gets WpfStudio's tools from a file in WpfStudio's data folder, named on its command line.",
        AgentToolWiring.Arguments => "Gets WpfStudio's address on its command line and the token from the session's environment.",
        AgentToolWiring.UserFile => "Reads WpfStudio's tools from its own configuration file in your profile, once you add them below.",
        _ => "Gets WPFSTUDIO_MCP_URL and WPFSTUDIO_MCP_TOKEN in its environment; use them in its arguments or its own configuration."
    };

    [ObservableProperty]
    public partial string Command { get; set; } = "";

    [ObservableProperty]
    public partial string Arguments { get; set; } = "";

    [ObservableProperty]
    public partial string ToolArguments { get; set; } = "";

    partial void OnCommandChanged(string value)
    {
        if (!_loading) _changed(this);
    }

    partial void OnArgumentsChanged(string value)
    {
        if (!_loading) _changed(this);
    }

    partial void OnToolArgumentsChanged(string value)
    {
        if (!_loading) _changed(this);
    }

    /// <summary>The program's full path, or null when it was not found.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInstalled), nameof(LocationText))]
    public partial string? Path { get; internal set; }

    /// <summary>False until the first search for the program has finished.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocationText))]
    public partial bool IsDetected { get; internal set; }

    public bool IsInstalled => Path is not null;
    public string LocationText => !IsDetected ? "Looking for it…" : Path ?? "Not installed";

    /// <summary>Puts back the built-in command and arguments.</summary>
    internal void Reset()
    {
        if (BuiltIn is not { } known) return;
        _loading = true;
        try
        {
            Command = known.Command;
            Arguments = known.Arguments;
            ToolArguments = known.ToolArguments;
        }
        finally
        {
            _loading = false;
        }
        _changed(this);
    }

    /// <summary>The saved form: for a built-in agent only what differs from WpfStudio's own values, so a later improvement to those still reaches the user.</summary>
    internal AgentEntry? ToEntry()
    {
        string? Changed(string value, string known) => value.Trim() == known ? null : value.Trim();
        if (BuiltIn is { } known)
        {
            var entry = new AgentEntry { Id = known.Id, Command = Changed(Command, known.Command), Arguments = Changed(Arguments, known.Arguments), ToolArguments = Changed(ToolArguments, known.ToolArguments) };
            return entry.Command is null && entry.Arguments is null && entry.ToolArguments is null ? null : entry;
        }
        return new AgentEntry { Id = Agent.Id, Name = Agent.Name, Command = Command.Trim(), Arguments = Arguments.Trim(), ToolArguments = ToolArguments.Trim() };
    }
}
