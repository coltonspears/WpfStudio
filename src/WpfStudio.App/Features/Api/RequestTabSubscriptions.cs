using CommunityToolkit.Mvvm.Messaging;

namespace WpfStudio.App.Features.Api;

/// <summary>Routes sub-editor and client <see cref="IMessenger"/> messages for one <see cref="ApiRequestTabViewModel"/>.</summary>
internal sealed class RequestTabSubscriptions :
    IRecipient<QueryChangedMessage>,
    IRecipient<PathParametersChangedMessage>,
    IRecipient<HeadersChangedMessage>,
    IRecipient<FormChangedMessage>,
    IRecipient<AuthChangedMessage>,
    IRecipient<ChecksChangedMessage>,
    IRecipient<ProxyChangedMessage>,
    IRecipient<RequestBodyModeChangedMessage>,
    IRecipient<RequestBodyEditedMessage>,
    IRecipient<RequestSettingsEditedMessage>,
    IRecipient<RequestStreamKindChangedMessage>,
    IRecipient<RequestMessagesEditedMessage>,
    IRecipient<RequestGrpcCallabilityChangedMessage>,
    IRecipient<ApiCollectionsChangedMessage>,
    IRecipient<ApiEnvironmentChangedMessage>,
    IRecipient<ApiProxyConfigurationChangedMessage>,
    IDisposable
{
    private readonly ApiRequestTabViewModel _tab;
    private readonly IMessenger _messenger;

    public RequestTabSubscriptions(ApiRequestTabViewModel tab, IMessenger messenger)
    {
        _tab = tab;
        _messenger = messenger;
    }

    public void Start()
    {
        _messenger.RegisterAll(this);
    }

    public void Dispose()
    {
        _messenger.UnregisterAll(this);
    }

    public void Receive(QueryChangedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.Query))
        {
            _tab.SyncUrlFromQuery();
        }
    }

    public void Receive(PathParametersChangedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.PathParameters))
        {
            _tab.Edited();
        }
    }

    public void Receive(HeadersChangedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.Headers))
        {
            _tab.Edited();
        }
    }

    public void Receive(FormChangedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.BodyEditor.Form))
        {
            _tab.Edited();
        }
    }

    public void Receive(AuthChangedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.Auth))
        {
            _tab.Edited();
        }
    }

    public void Receive(ChecksChangedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.Checks))
        {
            _tab.Edited();
        }
    }

    public void Receive(ProxyChangedMessage message)
    {
        if (!ReferenceEquals(message.Source, _tab.Proxy))
        {
            return;
        }

        _tab.Edited();
        _tab.DescribeProxy();
    }

    public void Receive(RequestBodyModeChangedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.BodyEditor))
        {
            _tab.ApplyBodyModeChange(message);
        }
    }

    public void Receive(RequestBodyEditedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.BodyEditor))
        {
            _tab.Edited();
        }
    }

    public void Receive(RequestSettingsEditedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.Settings))
        {
            _tab.Edited();
        }
    }

    public void Receive(RequestStreamKindChangedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.Stream))
        {
            _tab.SyncSendKind();
        }
    }

    public void Receive(RequestMessagesEditedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.Stream))
        {
            _tab.Edited();
        }
    }

    public void Receive(RequestGrpcCallabilityChangedMessage message)
    {
        if (ReferenceEquals(message.Source, _tab.BodyEditor.Grpc))
        {
            _tab.NotifySendCanExecuteChanged();
        }
    }

    public void Receive(ApiCollectionsChangedMessage message)
    {
        _tab.SyncLocation();
        _tab.DescribeProxy();
        _tab.PreviewVariables();
        _tab.Auth.RefreshStatus();
    }

    public void Receive(ApiEnvironmentChangedMessage message)
    {
        _tab.PreviewVariables();
    }

    public void Receive(ApiProxyConfigurationChangedMessage message)
    {
        _tab.DescribeProxy();
    }
}
