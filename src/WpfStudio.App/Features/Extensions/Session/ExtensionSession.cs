using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.App.Services;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Host;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Theming;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.App.Features.Extensions.Session;

/// <summary>
/// Runs the installed extensions from the start of the window to its end.
/// </summary>
public sealed class ExtensionSession : ObservableRecipient,
    IRecipient<ExtensionTroubleMessage>,
    IRecipient<ExtensionInstalledMessage>,
    IRecipient<ServiceMissingMessage>,
    IRecipient<PartsLateMessage>,
    IRecipient<ThemeChangedMessage>
{
    private const string OutputName = "Extensions";

    private readonly IExtensionStore _store;
    private readonly IGalleryCatalog _catalog;
    private readonly IExtensionHost _host;
    private readonly IStartRecord _record;
    private readonly IIdeOutput _output;
    private readonly IIdeStatus _status;
    private readonly ThemeResources _theme;
    private readonly IReadOnlyList<ISessionPart> _parts;
    private bool _isRunning;

    /// <summary>
    /// Creates the session. Nothing starts yet.
    /// </summary>
    public ExtensionSession(
        IExtensionStore store,
        IGalleryCatalog catalog,
        IExtensionHost host,
        IStartRecord record,
        IIdeOutput output,
        IIdeStatus status,
        ThemeResources theme,
        IEnumerable<ISessionPart> parts,
        IMessenger messenger)
        : base(messenger)
    {
        _store = store;
        _catalog = catalog;
        _host = host;
        _record = record;
        _output = output;
        _status = status;
        _theme = theme;
        _parts = [.. parts];
        IsActive = true;
    }

    /// <summary>
    /// Reads which extensions there are and adds them to the window.
    /// </summary>
    /// <param name="mode">Which extensions may run.</param>
    public async Task StartAsync(SessionMode mode)
    {
        await _store.OpenAsync();
        await _catalog.OpenAsync();
        _record.Open();
        await TurnOffCrashedAsync();
        if (mode == SessionMode.Normal)
        {
            _host.Prepare();
            _isRunning = true;
            foreach (var extension in _store.Extensions.Where(extension => extension is { IsEnabled: true, IsLeaving: false }).ToList())
            {
                await AddAsync(extension);
            }

            foreach (var part in _parts)
            {
                part.Begin();
            }

            _host.Begin();
        }

        Messenger.Send(new ExtensionsChangedMessage());
    }

    /// <summary>
    /// Ends every extension, because the window has closed.
    /// </summary>
    public void Stop()
    {
        _record.Close();
        if (_isRunning)
        {
            _host.Stop();
        }
    }

    /// <summary>
    /// Writes down which extension brings the program down, so that the next start leaves it off.
    /// </summary>
    /// <param name="error">What ends the program.</param>
    public void Blame(Exception error)
    {
        if (_host.OwnerOf(error) is { } extension)
        {
            _record.Begin(extension);
        }
    }

    /// <inheritdoc/>
    public void Receive(ExtensionTroubleMessage message)
    {
        // What is known from the code that failed is the extension's id.
        var owner = _store.Extensions.FirstOrDefault(extension => extension.Id.Equals(message.Owner, StringComparison.OrdinalIgnoreCase))?.Name ?? message.Owner;
        _status.Text = $"{owner}: {message.Error.Message}";
        _output.Write(OutputName, $"{owner} failed.{Environment.NewLine}{message.Error}{Environment.NewLine}");
    }

    /// <inheritdoc/>
    public void Receive(ServiceMissingMessage message) =>
        _output.Write(OutputName, $"An extension asked for {message.Name}, which WpfStudio doesn't have yet.{Environment.NewLine}");

    /// <inheritdoc/>
    public void Receive(PartsLateMessage message) => _status.Text = $"{message.Extension} works in full only after WpfStudio has been restarted.";

    /// <inheritdoc/>
    public void Receive(ExtensionInstalledMessage message)
    {
        if (_isRunning)
        {
            _ = AddAsync(message.Extension);
        }
    }

    /// <inheritdoc/>
    public void Receive(ThemeChangedMessage message)
    {
        if (_isRunning)
        {
            _theme.Refresh();
        }
    }

    private async Task AddAsync(InstalledExtension extension)
    {
        try
        {
            if (await _store.ReadIndexAsync(extension) is { } index)
            {
                _host.Add(index, _store.FolderOf(extension));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // One extension that can't be added must not keep the others away.
            Receive(new ExtensionTroubleMessage(extension.Name, error));
        }
    }

    private async Task TurnOffCrashedAsync()
    {
        foreach (var extension in _store.Extensions.Where(extension => _record.Crashed.Contains(extension.Id, StringComparer.OrdinalIgnoreCase)).ToList())
        {
            await _store.UpdateAsync(extension with
            {
                IsEnabled = false,
                Trouble = "WpfStudio ended while this extension was running, so it was turned off. Turn it on to try again."
            });
            _output.Write(OutputName, $"{extension.Name} was turned off, because WpfStudio ended unexpectedly while it was starting or because of it.{Environment.NewLine}");
        }
    }
}
