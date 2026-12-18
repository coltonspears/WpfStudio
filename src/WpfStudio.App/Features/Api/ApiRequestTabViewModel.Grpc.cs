using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>A gRPC request: its descriptors, service, method and deadline. The message is the body; the metadata is the headers.</summary>
public sealed partial class ApiRequestTabViewModel
{
    /// <summary>The method shown in the method box and the sidebar for a gRPC request.</summary>
    public const string GrpcMethodLabel = "GRPC";

    public GrpcRequestViewModel Grpc { get; }
    public bool HasGrpcBody => BodyMode == BodyMode.Grpc;

    /// <summary>Send is off for a gRPC method this client cannot call, such as a client stream; the gRPC section says why.</summary>
    private bool CanSend() => !HasGrpcBody || Grpc.CanCall;

    internal void GrpcEdited() => Edited();

    internal void GrpcCallabilityChanged() => SendCommand.NotifyCanExecuteChanged();

    /// <summary>Choosing gRPC shows GRPC as the method; leaving it for another body goes back to POST.</summary>
    private void GrpcBodyModeChanged(BodyMode value)
    {
        GrpcCallabilityChanged();
        if (_loading) return;
        if (value == BodyMode.Grpc)
        {
            Method = GrpcMethodLabel;
            Section = BodySection;
            Grpc.EnsureLoaded();
        }
        else if (Method.Trim().Equals(GrpcMethodLabel, StringComparison.OrdinalIgnoreCase)) Method = "POST";
    }
}
