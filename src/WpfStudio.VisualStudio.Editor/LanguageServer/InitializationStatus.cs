namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// How far the start of a server has come.
    /// </summary>
    public enum InitializationStatus
    {
        InitializationNotStarted = 0,
        InitializationStarted = 1,
        ActivatingLanguageClient = 10,
        CreatingJsonRpcObject = 20,
        ConfiguringRemoteCustomMessageTarget = 30,
        ConfiguringTracing = 40,
        StartingJsonRpcConnection = 50,
        AttachingRpcObjectForCustomMessaging = 60,
        SendingInitializeRequest = 70,
        SendingInitializedNotification = 80,
        SubscribingToDisconnectionEvents = 90,
        InitializationComplete = 100
    }
}
