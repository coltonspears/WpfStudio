using System.Collections.Specialized;
using System.Windows.Controls;

namespace WpfStudio.App.Features.Api;

/// <summary>Lists a server stream's messages and keeps the newest in view as they arrive.</summary>
public partial class GrpcStreamView : UserControl
{
    private INotifyCollectionChanged? _messages;

    public GrpcStreamView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow();
        Unloaded += (_, _) =>
        {
            if (_messages is not null) _messages.CollectionChanged -= Added;
            _messages = null;
        };
        Loaded += (_, _) => Follow();
    }

    private void Follow()
    {
        if (_messages is not null) _messages.CollectionChanged -= Added;
        _messages = (DataContext as GrpcRequestViewModel)?.StreamMessages;
        if (_messages is not null) _messages.CollectionChanged += Added;
    }

    private void Added(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is { Count: > 0 } items) MessageList.ScrollIntoView(items[^1]);
    }
}
