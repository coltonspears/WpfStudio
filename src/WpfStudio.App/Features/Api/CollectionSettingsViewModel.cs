using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// A collection's name, description, variables, sign-in and proxy, edited on a copy until saved.
/// </summary>
public sealed partial class CollectionSettingsViewModel : ObservableRecipient, IRecipient<ProxyEditedMessage>
{
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ApiCollection _collection;
    private readonly ProxyConfiguration _application;

    /// <summary>
    /// Shows a collection's settings. The <paramref name="messenger"/> is this dialog's own, and
    /// <paramref name="application"/> is the proxy in Settings, which the collection's can stand in for.
    /// </summary>
    public CollectionSettingsViewModel(
        IMessenger messenger,
        ApiCollection collection,
        ProxyConfiguration application,
        OAuthTokenRequester? requestToken = null)
        : base(messenger)
    {
        _collection = collection;
        _application = application;
        Name = collection.Name;
        Description = collection.Description;
        Variables = new KeyValueTableViewModel(messenger, new KeyValueTableOptions
        {
            KeyPlaceholder = "Variable",
            CanMarkSecrets = true,
        });
        Variables.Load(collection.Variables);
        Auth = new AuthEditorViewModel(messenger, EditorTarget.Collection, requestToken);
        Auth.Load(collection.Auth);
        Proxy = new ProxyEditorViewModel(messenger, EditorTarget.Collection);
        Proxy.Load(collection.Proxy);
        DescribeProxy();
        Source = DescribeSource(collection);
        IsActive = true;
    }

    /// <summary>
    /// The variables every request in the collection can use.
    /// </summary>
    public KeyValueTableViewModel Variables { get; }

    /// <summary>
    /// The sign-in that the collection's requests can inherit.
    /// </summary>
    public AuthEditorViewModel Auth { get; }

    /// <summary>
    /// The proxy that the collection's requests can inherit.
    /// </summary>
    public ProxyEditorViewModel Proxy { get; }

    /// <summary>
    /// Where the collection was imported from, or that it was made here.
    /// </summary>
    public string Source { get; }

    /// <summary>
    /// Ends when the dialog closes: true when the settings were saved.
    /// </summary>
    public Task<bool> Completion => _completion.Task;

    /// <summary>
    /// The collection's name, which cannot be empty.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Name { get; set; }

    /// <summary>
    /// What the collection is for.
    /// </summary>
    [ObservableProperty]
    public partial string Description { get; set; }

    /// <summary>
    /// The part of the settings that is shown.
    /// </summary>
    [ObservableProperty]
    public partial string Section { get; set; } = "Variables";

    [RelayCommand]
    private void ShowSection(string? section)
    {
        if (!string.IsNullOrEmpty(section))
        {
            Section = section;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        _collection.Name = Name.Trim();
        _collection.Description = Description;
        _collection.Variables = Variables.ToModels();
        _collection.Auth = Auth.ToModel();
        _collection.Proxy = Proxy.ToModel();
        _completion.TrySetResult(true);
    }

    [RelayCommand]
    private void Cancel() => _completion.TrySetResult(false);

    /// <summary>
    /// The proxy was edited, so where requests go is worked out again.
    /// </summary>
    public void Receive(ProxyEditedMessage message) => DescribeProxy();

    private void DescribeProxy() => Proxy.Describe(ProxyResolution.Resolve(_application, Proxy.ToModel(), null));

    private bool CanSave() => !string.IsNullOrWhiteSpace(Name);

    private static string DescribeSource(ApiCollection collection)
    {
        if (collection.Source is not { } source)
        {
            return "Created in WpfStudio";
        }

        var schemas = collection.HasSpecification ? " · its schemas can generate C# models" : "";

        return $"Imported from {source.Format} · {source.Location} · {source.ImportedAt.LocalDateTime:g}{schemas}";
    }
}
