namespace Microsoft.VisualStudio.Shell.ServiceBroker;

/// <summary>
/// Who may use a service.
/// </summary>
[Flags]
public enum ServiceAudience
{
    None = 0,
    Process = 1,
    Local = Process | 2,
    RemoteExclusiveClient = 256,
    LiveShareGuest = 1024,
    RemoteExclusiveServer = 2048,
    AllClientsIncludingGuests = Local | RemoteExclusiveClient | LiveShareGuest,
    PublicSdk = 268435456
}
