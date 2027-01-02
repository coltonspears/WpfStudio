using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Mcp;

namespace WpfStudio.App.Features.Agents;

/// <summary>One tool set on the settings page: what it is for and its tools.</summary>
public sealed record McpProviderItem(string Title, string Summary, IReadOnlyList<McpToolItem> Tools);

/// <summary>One tool: what the agent is told about it, and whether the current permissions offer it.</summary>
public sealed record McpToolItem(string Name, string Title, string Description, McpAccess Access, bool IsAllowed)
{
    /// <summary>What the tool does, in one sentence; the rest of the description tells a model how to call it.</summary>
    public string Summary => FirstSentence(Description);

    /// <summary>The permission that offers it, as the Permissions page names it.</summary>
    public string Permission => Access switch
    {
        McpAccess.Read => "Read",
        McpAccess.Control => "Control the IDE",
        McpAccess.Build => "Build and test",
        _ => "Start programs",
    };

    public string AccessText => IsAllowed ? Permission : "Needs " + Permission;

    public bool Matches(string word) => Name.Contains(word, StringComparison.OrdinalIgnoreCase) || Title.Contains(word, StringComparison.CurrentCultureIgnoreCase)
        || Description.Contains(word, StringComparison.CurrentCultureIgnoreCase);

    internal static string FirstSentence(string text)
    {
        var depth = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is '(' or '[') depth++;
            else if (text[index] is ')' or ']') depth--;
            else if (text[index] == '\n') return text[..index].TrimEnd();
            // A full stop inside a name (.nettrace) or an abbreviation (e.g. this) does not end the sentence: a capital after it does.
            else if (text[index] == '.' && depth <= 0 && index + 2 < text.Length && text[index + 1] == ' ' && char.IsUpper(text[index + 2])) return text[..(index + 1)];
        }
        return text;
    }
}

public sealed record McpActivityItem(string Time, string Tool, string Client, string Duration, string? Error)
{
    public bool Failed => Error is not null;
}

/// <summary>
/// The MCP server's pages under Settings › Agents: turn it on, see how to connect a client to it, decide what a client may do, and
/// watch what it did. A change takes effect at once; the server restarts with it.
/// </summary>
public sealed partial class McpSettingsViewModel : ObservableObject, IDisposable
{
    private const int ShownActivity = 60;
    private readonly McpServerController _controller;
    private readonly IClipboardService _clipboard;
    private readonly IUserDialogService _dialogs;
    private readonly IDesktopService _desktop;
    private readonly IUiDispatcher _dispatcher;
    private bool _loading, _disposed;
    private ToolListing? _listed;

    public McpSettingsViewModel(McpServerController controller, IClipboardService clipboard, IUserDialogService dialogs, IDesktopService desktop, IUiDispatcher dispatcher)
    {
        _controller = controller; _clipboard = clipboard; _dialogs = dialogs; _desktop = desktop; _dispatcher = dispatcher;
        controller.Changed += ControllerChanged;
        controller.Activity.Added += ActivityAdded;
        Refresh();
    }

    public IReadOnlyList<string> Clients { get; } = ["Claude Code (command)", "Claude Code (a project's .mcp.json)", "Cursor (.cursor/mcp.json)", "VS Code (.vscode/mcp.json)"];
    public ObservableCollection<McpActivityItem> Activity { get; } = [];

    [ObservableProperty] public partial bool IsEnabled { get; set; }
    [ObservableProperty] public partial int Port { get; set; } = StudioMcpOptions.DefaultPort;
    [ObservableProperty] public partial bool AllowControl { get; set; } = true;
    [ObservableProperty] public partial bool AllowBuild { get; set; }
    [ObservableProperty] public partial bool AllowLaunch { get; set; }
    [ObservableProperty] public partial bool AllowSaveDocuments { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TokenText), nameof(RevealLabel), nameof(SetupPreview), nameof(SetupNote))] public partial bool ShowToken { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Setup), nameof(SetupPreview))] public partial int SelectedClient { get; set; }
    [ObservableProperty] public partial bool IsRunning { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "Off";
    [ObservableProperty] public partial string StatusDetail { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] public partial string Error { get; set; } = "";
    public bool HasError => Error.Length > 0;
    [ObservableProperty] public partial string Notice { get; set; } = "";
    [ObservableProperty] public partial string Endpoint { get; set; } = "";
    /// <summary>Every tool set, by title. Empty until <see cref="ListToolsAsync"/> has listed them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownProviders))]
    [NotifyPropertyChangedFor(nameof(ToolRows))]
    [NotifyPropertyChangedFor(nameof(ToolCountText))]
    [NotifyPropertyChangedFor(nameof(HasNoMatch))]
    public partial IReadOnlyList<McpProviderItem> Providers { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownProviders))]
    [NotifyPropertyChangedFor(nameof(ToolRows))]
    [NotifyPropertyChangedFor(nameof(HasNoMatch))]
    public partial string ToolFilter { get; set; } = "";

    /// <summary>The tool sets with a tool that has every word of the filter; a set whose own title or summary has them shows all its tools.</summary>
    public IReadOnlyList<McpProviderItem> ShownProviders
    {
        get
        {
            var words = ToolFilter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length == 0) return Providers;
            return [.. Providers
                .Select(provider => words.All(word => provider.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase))
                    ? provider
                    : provider with { Tools = [.. provider.Tools.Where(tool => words.All(tool.Matches))] })
                .Where(provider => provider.Tools.Count > 0)];
        }
    }

    /// <summary>The shown tool sets as the rows of one list, each set's heading before its tools, so that the page builds only the rows in view.</summary>
    public IReadOnlyList<object> ToolRows => [.. ShownProviders.SelectMany(provider => provider.Tools.Prepend<object>(provider))];

    /// <summary>The filter leaves nothing, as opposed to the tools not being listed yet.</summary>
    public bool HasNoMatch => Providers.Count > 0 && ShownProviders.Count == 0;

    public string ToolCountText
    {
        get
        {
            if (Providers.Count == 0) return "Listing the tools…";
            var tools = Providers.SelectMany(provider => provider.Tools).ToList();
            var allowed = tools.Count(tool => tool.IsAllowed);
            return allowed == tools.Count ? $"An agent is offered all {tools.Count} tools." : $"With the permissions you have given, an agent is offered {allowed} of {tools.Count} tools.";
        }
    }
    [ObservableProperty] public partial string Message { get; set; } = "";
    public bool HasActivity => Activity.Count > 0;
    public string RevealLabel => ShowToken ? "Hide" : "Reveal";
    public string TokenText => ShowToken ? _controller.Token : new string('•', Math.Min(32, Math.Max(8, _controller.Token.Length)));

    /// <summary>What the user pastes into the selected client. It carries the token, so it is only as public as the token.</summary>
    public string Setup => SetupFor(_controller.Token);
    /// <summary>The same text for the screen: the token is written out only while it is revealed, so a shared screen or a screenshot does not leak it.</summary>
    public string SetupPreview => ShowToken ? Setup : SetupFor(TokenText);
    /// <summary>Says which of the two the screen shows, so nobody selects the masked text and pastes dots into a client.</summary>
    public string SetupNote => ShowToken
        ? "Run the command, or add the entry to the client's configuration file, then restart the client. This text contains the token."
        : "Run the command, or add the entry to the client's configuration file, then restart the client. The token is hidden here: Copy takes the text with the real token, and Reveal shows it.";

    private string SetupFor(string token) => SelectedClient switch
    {
        1 => McpClientSetup.McpServersJson(_controller.Endpoint, token),
        2 => McpClientSetup.CursorJson(_controller.Endpoint, token),
        3 => McpClientSetup.VsCodeJson(_controller.Endpoint, token),
        _ => McpClientSetup.ClaudeCode(_controller.Endpoint, token),
    };

    partial void OnIsEnabledChanged(bool value) => Apply(configuration => configuration with { Enabled = value });
    partial void OnPortChanged(int value) => Apply(configuration => configuration with { Port = value });
    partial void OnAllowControlChanged(bool value) => Apply(configuration => configuration with { AllowControl = value });
    partial void OnAllowBuildChanged(bool value) => Apply(configuration => configuration with { AllowBuild = value });
    partial void OnAllowLaunchChanged(bool value) => Apply(configuration => configuration with { AllowLaunch = value });
    partial void OnAllowSaveDocumentsChanged(bool value) => Apply(configuration => configuration with { AllowSaveDocuments = value });

    private void Apply(Func<McpConfiguration, McpConfiguration> change)
    {
        if (_loading || _disposed) return;
        ApplyAsync(change).Forget(ex => _dispatcher.Post(() => Message = ex.Message));
    }
    private async Task ApplyAsync(Func<McpConfiguration, McpConfiguration> change)
    {
        Message = "";
        try { await _controller.ApplyAsync(change); }
        catch (ArgumentException ex) { Message = ex.Message; }
    }

    [RelayCommand] private void ToggleToken() { ShowToken = !ShowToken; KeepToken(); }
    [RelayCommand] private void CopyToken() { Copy(_controller.Token, "Token copied. Anyone who has it can use the tools while WpfStudio runs."); KeepToken(); }
    [RelayCommand] private void CopySetup() { Copy(Setup, "Copied. It contains the token; paste it only into the client's own configuration."); KeepToken(); }
    // A token that has left this page is one a client will be given, so it has to be the one the next start uses.
    private void KeepToken() => _controller.PersistTokenAsync().Forget(ex => _dispatcher.Post(() => Message = "The token could not be saved: " + ex.Message));
    [RelayCommand] private void CopyEndpoint() => Copy(_controller.Endpoint.ToString(), "Address copied.");
    private void Copy(string text, string done) => Message = _clipboard.TrySetText(text) ? done : "Another application is using the clipboard. Try again.";

    [RelayCommand]
    private async Task RegenerateTokenAsync()
    {
        if (!await _dialogs.ConfirmAsync("Replace the token", "Every agent connected with the current token stops working until it is given the new one. Replace it?")) return;
        await _controller.RegenerateTokenAsync();
        Message = "A new token is in use. Update each client with it.";
    }

    [RelayCommand]
    private void OpenTraceFolder()
    {
        System.IO.Directory.CreateDirectory(_controller.TraceDirectory);
        _desktop.Reveal(_controller.TraceDirectory);
    }

    [RelayCommand] private void ClearActivity() { Activity.Clear(); OnPropertyChanged(nameof(HasActivity)); }

    private void ControllerChanged() => _dispatcher.Post(Refresh);

    private void ActivityAdded(McpActivity activity) => _dispatcher.Post(() =>
    {
        if (_disposed) return;
        Activity.Insert(0, Item(activity));
        while (Activity.Count > ShownActivity) Activity.RemoveAt(Activity.Count - 1);
        OnPropertyChanged(nameof(HasActivity));
    });

    private static McpActivityItem Item(McpActivity activity) => new(activity.Time.LocalDateTime.ToString("T", System.Globalization.CultureInfo.CurrentCulture), activity.Tool,
        activity.Client.Length == 0 ? "unnamed client" : activity.Client, activity.DurationMs >= 1000 ? $"{activity.DurationMs / 1000:0.0} s" : $"{activity.DurationMs:0} ms", activity.Error);

    /// <summary>Brings the page in line with the controller: after loading, and after each start, stop or failure.</summary>
    public void Refresh()
    {
        if (_disposed) return;
        _loading = true;
        try
        {
            var configuration = _controller.Configuration;
            IsEnabled = configuration.Enabled; Port = configuration.Port; AllowControl = configuration.AllowControl; AllowBuild = configuration.AllowBuild; AllowLaunch = configuration.AllowLaunch; AllowSaveDocuments = configuration.AllowSaveDocuments;
        }
        finally { _loading = false; }
        IsRunning = _controller.IsRunning;
        Endpoint = _controller.Endpoint.ToString();
        Error = _controller.Error ?? "";
        Notice = _controller.TokenWasReplaced ? "The saved token could not be unlocked by this Windows account, so a new one was made. Give it to each client." : "";
        StatusText = IsRunning ? "Running" : IsEnabled ? "Not running" : "Off";
        StatusDetail = IsRunning ? $"Listening on this computer only · {_controller.ToolNames.Count} tools" : IsEnabled ? "The server could not start." : "Nothing is listening. No agent can reach WpfStudio.";
        // Once the Tools page has been shown, it follows the permissions.
        if (_listed is not null) ListToolsAsync().Forget();
        if (Activity.Count == 0) foreach (var entry in _controller.Activity.Recent.Reverse().Take(ShownActivity)) Activity.Add(Item(entry));
        OnPropertyChanged(nameof(HasActivity)); OnPropertyChanged(nameof(TokenText)); OnPropertyChanged(nameof(Setup)); OnPropertyChanged(nameof(SetupPreview));
    }

    /// <summary>
    /// Lists the tools for the Tools page, called when it is shown. Listing builds every tool with the schema of its arguments,
    /// which takes about half a second the first time, so it happens off the UI thread; the list shown before stays until then.
    /// </summary>
    public async Task ListToolsAsync()
    {
        var configuration = _controller.Configuration;
        var listing = new ToolListing(configuration, _controller.ToolsVersion);
        if (_disposed || _listed == listing)
        {
            return;
        }

        _listed = listing;
        var providers = await Task.Run(() => _controller.Providers
            .Select(provider => ProviderItem(provider, configuration))
            .OrderBy(provider => provider.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray());
        // The permissions changed while these were listed: the listing that change started is the one to show.
        if (!_disposed && _listed == listing)
        {
            Providers = providers;
        }
    }

    private static McpProviderItem ProviderItem(IMcpToolProvider provider, McpConfiguration configuration)
    {
        var options = new StudioMcpOptions { Port = configuration.Port, Token = "", TraceDirectory = "", AllowControl = configuration.AllowControl, AllowBuild = configuration.AllowBuild, AllowLaunch = configuration.AllowLaunch, AllowSaveDocuments = configuration.AllowSaveDocuments };
        var tools = provider.CreateTools(options)
            .Select(tool => (tool.Access, Tool: tool.Tool.ProtocolTool))
            .Select(tool => new McpToolItem(tool.Tool.Name, tool.Tool.Title ?? tool.Tool.Annotations?.Title ?? tool.Tool.Name, tool.Tool.Description ?? "", tool.Access, options.Allows(tool.Access)));
        return new(provider.Title, provider.Summary, [.. tools]);
    }

    // What a list of tools depends on.
    private sealed record ToolListing(McpConfiguration Configuration, int ToolsVersion);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _controller.Changed -= ControllerChanged;
        _controller.Activity.Added -= ActivityAdded;
    }
}
