using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Mcp;

namespace WpfStudio.App.Features.Agents;

/// <summary>One tool set on the settings page: what it is for and which of its tools the current access allows.</summary>
public sealed record McpProviderItem(string Title, string Summary, string Tools, int ToolCount);

public sealed record McpActivityItem(string Time, string Tool, string Client, string Duration, string? Error)
{
    public bool Failed => Error is not null;
}

/// <summary>
/// Settings › Agents: turn the MCP server on, see how to connect a client to it, decide what a client may do, and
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
    private IReadOnlyList<McpProviderItem>? _providers;

    public McpSettingsViewModel(McpServerController controller, IClipboardService clipboard, IUserDialogService dialogs, IDesktopService desktop, IUiDispatcher dispatcher)
    {
        _controller = controller;
        _clipboard = clipboard;
        _dialogs = dialogs;
        _desktop = desktop;
        _dispatcher = dispatcher;
        controller.Changed += ControllerChanged;
        controller.Activity.Added += ActivityAdded;
        Refresh();
    }

    public IReadOnlyList<string> Clients { get; } = ["Claude Code (command)", "Claude Code (a project's .mcp.json)", "Cursor (.cursor/mcp.json)", "VS Code (.vscode/mcp.json)"];
    public ObservableCollection<McpActivityItem> Activity { get; } = [];

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial int Port { get; set; } = StudioMcpOptions.DefaultPort;

    [ObservableProperty]
    public partial bool AllowControl { get; set; } = true;

    [ObservableProperty]
    public partial bool AllowBuild { get; set; }

    [ObservableProperty]
    public partial bool AllowLaunch { get; set; }

    [ObservableProperty]
    public partial bool AllowSaveDocuments { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TokenText), nameof(RevealLabel), nameof(SetupPreview), nameof(SetupNote))]
    public partial bool ShowToken { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Setup), nameof(SetupPreview))]
    public partial int SelectedClient { get; set; }

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Off";

    [ObservableProperty]
    public partial string StatusDetail { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; set; } = "";

    public bool HasError => Error.Length > 0;

    [ObservableProperty]
    public partial string Notice { get; set; } = "";

    [ObservableProperty]
    public partial string Endpoint { get; set; } = "";

    /// <summary>Made when the page first asks for it: listing a provider's tools builds each one, with the schema of its arguments.</summary>
    public IReadOnlyList<McpProviderItem> Providers => _providers ??= [.. _controller.Providers.Select(provider => ProviderItem(provider, _controller.Configuration))];

    [ObservableProperty]
    public partial string Message { get; set; } = "";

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
        try
        {
            await _controller.ApplyAsync(change);
        }
        catch (ArgumentException ex)
        {
            Message = ex.Message;
        }
    }

    [RelayCommand]
    private void ToggleToken()
    {
        ShowToken = !ShowToken;
        KeepToken();
    }

    [RelayCommand]
    private void CopyToken()
    {
        Copy(_controller.Token, "Token copied. Anyone who has it can use the tools while WpfStudio runs.");
        KeepToken();
    }

    [RelayCommand]
    private void CopySetup()
    {
        Copy(Setup, "Copied. It contains the token; paste it only into the client's own configuration.");
        KeepToken();
    }

    // A token that has left this page is one a client will be given, so it has to be the one the next start uses.
    private void KeepToken() => _controller.PersistTokenAsync().Forget(ex => _dispatcher.Post(() => Message = "The token could not be saved: " + ex.Message));

    [RelayCommand]
    private void CopyEndpoint() => Copy(_controller.Endpoint.ToString(), "Address copied.");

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

    [RelayCommand]
    private void ClearActivity()
    {
        Activity.Clear();
        OnPropertyChanged(nameof(HasActivity));
    }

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
            IsEnabled = configuration.Enabled;
            Port = configuration.Port;
            AllowControl = configuration.AllowControl;
            AllowBuild = configuration.AllowBuild;
            AllowLaunch = configuration.AllowLaunch;
            AllowSaveDocuments = configuration.AllowSaveDocuments;
        }
        finally
        {
            _loading = false;
        }
        IsRunning = _controller.IsRunning;
        Endpoint = _controller.Endpoint.ToString();
        Error = _controller.Error ?? "";
        Notice = _controller.TokenWasReplaced ? "The saved token could not be unlocked by this Windows account, so a new one was made. Give it to each client." : "";
        StatusText = IsRunning ? "Running" : IsEnabled ? "Not running" : "Off";
        StatusDetail = IsRunning ? $"Listening on this computer only · {_controller.ToolNames.Count} tools" : IsEnabled ? "The server could not start." : "Nothing is listening. No agent can reach WpfStudio.";
        _providers = null;
        OnPropertyChanged(nameof(Providers));
        if (Activity.Count == 0) foreach (var entry in _controller.Activity.Recent.Reverse().Take(ShownActivity)) Activity.Add(Item(entry));
        OnPropertyChanged(nameof(HasActivity));
        OnPropertyChanged(nameof(TokenText));
        OnPropertyChanged(nameof(Setup));
        OnPropertyChanged(nameof(SetupPreview));
    }

    private static McpProviderItem ProviderItem(IMcpToolProvider provider, McpConfiguration configuration)
    {
        var options = new StudioMcpOptions { Port = configuration.Port, Token = "", TraceDirectory = "", AllowControl = configuration.AllowControl, AllowBuild = configuration.AllowBuild, AllowLaunch = configuration.AllowLaunch, AllowSaveDocuments = configuration.AllowSaveDocuments };
        var tools = provider.CreateTools(options).Where(tool => options.Allows(tool.Access)).Select(tool => tool.Tool.ProtocolTool.Name).Order(StringComparer.Ordinal).ToArray();
        return new(provider.Title, provider.Summary, string.Join("  ", tools), tools.Length);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _controller.Changed -= ControllerChanged;
        _controller.Activity.Added -= ActivityAdded;
    }
}
