using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>Identifies which request section a <see cref="KeyValueTableViewModel"/> represents so it sends a distinct message.</summary>
public enum KeyValueTableRole
{
    Generic,
    Query,
    PathParameters,
    Headers,
    Form,
}

// ------------------------------------------------------------------ Sub-editor row and table messages

public sealed record KeyValueRowChangedMessage(KeyValueRowViewModel Source);

public sealed record QueryChangedMessage(KeyValueTableViewModel Source);

public sealed record PathParametersChangedMessage(KeyValueTableViewModel Source);

public sealed record HeadersChangedMessage(KeyValueTableViewModel Source);

public sealed record FormChangedMessage(KeyValueTableViewModel Source);

public sealed record KeyValueTableChangedMessage(KeyValueTableViewModel Source);

public sealed record AuthChangedMessage(AuthEditorViewModel Source);

public sealed record ResponseTestRowChangedMessage(ResponseTestRowViewModel Source);

public sealed record ResponseCaptureRowChangedMessage(ResponseCaptureRowViewModel Source);

public sealed record ChecksChangedMessage(ChecksEditorViewModel Source);

public sealed record ProxyChangedMessage(ProxyEditorViewModel Source);

// ------------------------------------------------------------------ Request tab composition messages

public sealed record RequestBodyModeChangedMessage(
    RequestBodyViewModel Source,
    BodyMode Mode,
    string? SuggestedMethod);

public sealed record RequestBodyEditedMessage(RequestBodyViewModel Source);

public sealed record RequestSettingsEditedMessage(RequestSettingsViewModel Source);

public sealed record RequestTabUrlChangedMessage(ApiRequestTabViewModel Source);

public sealed record RequestStreamKindChangedMessage(ApiStreamViewModel Source);

public sealed record RequestMessagesEditedMessage(ApiStreamViewModel Source);

public sealed record RequestGrpcCallabilityChangedMessage(GrpcRequestViewModel Source);

// ------------------------------------------------------------------ API client broadcasts

public sealed record ApiCollectionsChangedMessage();

public sealed record ApiEnvironmentChangedMessage();

public sealed record ApiProxyConfigurationChangedMessage();

// ------------------------------------------------------------------ Runner and mock server messages

public sealed record ApiDataRunChangedMessage(
    ApiDataRunViewModel Source,
    string? PropertyName = null);

public sealed record MockResponseChangedMessage(MockResponseViewModel Source);

public sealed record MockRouteChangedMessage(
    MockRouteViewModel Source,
    bool Immediate);
