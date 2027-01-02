namespace WpfStudio.Extensibility;

/// <summary>
/// Sent after the user has changed settings of an extension.
/// </summary>
/// <typeparam name="TSettings">The settings.</typeparam>
/// <param name="Settings">The settings as they are now.</param>
public sealed record SettingsSavedMessage<TSettings>(TSettings Settings);
