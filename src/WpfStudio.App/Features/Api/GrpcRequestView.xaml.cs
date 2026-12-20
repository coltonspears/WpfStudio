using System.Windows.Controls;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Hosts a gRPC request. The view is reused when another request tab is selected; whenever it shows a tab's gRPC
/// section, that tab's .proto files are read if they have not been yet.
/// </summary>
public partial class GrpcRequestView : UserControl
{
    public GrpcRequestView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Shown();
        IsVisibleChanged += (_, _) => Shown();
    }

    private void Shown()
    {
        if (IsVisible && DataContext is ApiRequestTabViewModel { BodyEditor.HasGrpcBody: true } tab)
        {
            tab.BodyEditor.Grpc.EnsureLoaded();
        }
    }
}
