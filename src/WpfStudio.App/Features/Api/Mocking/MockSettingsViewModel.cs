using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The mock server's settings apart from its routes: the port, CORS, and the environment that fills in variables.
/// </summary>
public sealed partial class MockSettingsViewModel : ObservableRecipient
{
    private const string UsualVariable = "baseUrl";

    internal MockSettingsViewModel(IMessenger messenger, ObservableCollection<ApiEnvironment> environments)
        : base(messenger) => Environments = environments;

    /// <summary>
    /// The API client's environments to choose from.
    /// </summary>
    public ObservableCollection<ApiEnvironment> Environments { get; }

    /// <summary>
    /// The port to listen on, unless Windows chooses one.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial int Port { get; set; } = 5050;

    /// <summary>
    /// Windows chooses a port that nothing else uses, each time the server starts.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial bool ShouldUseFreePort { get; set; } = true;

    /// <summary>
    /// Any page in a browser may call the mock.
    /// </summary>
    [ObservableProperty]
    public partial bool ShouldAllowCors { get; set; }

    /// <summary>
    /// The environment whose variables are filled into responses, and that can be pointed at the mock.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VariableSuggestions))]
    public partial ApiEnvironment? Environment { get; set; }

    /// <summary>
    /// The variable of the environment that is set to the mock's address.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedRecipients]
    public partial string VariableName { get; set; } = UsualVariable;

    /// <summary>
    /// baseUrl, and the variables of the chosen environment that hold an address.
    /// </summary>
    public IReadOnlyList<string> VariableSuggestions
    {
        get
        {
            var names = Environment?.Variables.Select(variable => variable.Key.Trim()) ?? [];

            return names
                .Where(IsNameOfAddress)
                .Prepend(UsualVariable)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
    }

    /// <summary>
    /// Shows saved settings, with <paramref name="active"/> as the environment when none was saved or it is gone.
    /// </summary>
    internal void Load(MockDefinition definition, ApiEnvironment active)
    {
        ShouldUseFreePort = definition.Port == 0;
        if (definition.Port is > 0 and <= 65535)
        {
            Port = definition.Port;
        }

        ShouldAllowCors = definition.Cors;
        VariableName = string.IsNullOrWhiteSpace(definition.BaseUrlVariable) ? UsualVariable : definition.BaseUrlVariable;
        Environment = Environments.FirstOrDefault(environment => IsSaved(environment, definition)) ?? active;
    }

    /// <summary>
    /// Puts the settings into <paramref name="definition"/>, as they are saved.
    /// </summary>
    internal void WriteTo(MockDefinition definition)
    {
        definition.Port = ShouldUseFreePort ? 0 : Port;
        definition.Cors = ShouldAllowCors;
        definition.EnvironmentId = Environment is { Id.Length: > 0 } ? Environment.Id : null;
        definition.BaseUrlVariable = VariableName.Trim();
    }

    // One message for a property of any type, in place of the toolkit's PropertyChangedMessage<T>.
    protected override void Broadcast<T>(T oldValue, T newValue, string? propertyName) =>
        Messenger.Send<MockEditedMessage>();

    partial void OnShouldAllowCorsChanged(bool value) => Messenger.Send<MockRoutesChangedMessage>();

    partial void OnEnvironmentChanged(ApiEnvironment? value) => Messenger.Send<MockRoutesChangedMessage>();

    // The entry for no environment has an empty id, which a definition without one must not match.
    private static bool IsSaved(ApiEnvironment environment, MockDefinition definition) =>
        environment.Id.Length > 0 && environment.Id == definition.EnvironmentId;

    private static bool IsNameOfAddress(string name) =>
        name.Contains("url", StringComparison.OrdinalIgnoreCase) || name.Contains("host", StringComparison.OrdinalIgnoreCase);
}
