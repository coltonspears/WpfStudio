using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Asks the authorization server for a token with the settings shown, for "Get new token". Null when nothing was
/// obtained; the owner has then said why.
/// </summary>
public delegate Task<OAuthToken?> OAuthTokenRequester(OAuthSettings settings, CancellationToken cancellationToken);
