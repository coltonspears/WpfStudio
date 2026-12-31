using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Another kind of body was chosen, which can call for another method.
/// </summary>
public sealed record BodyModeChangedMessage(BodyMode Mode);
