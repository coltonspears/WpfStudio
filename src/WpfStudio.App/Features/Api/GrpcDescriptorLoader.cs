using WpfStudio.Api.Grpc;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Reads the descriptors a request's gRPC section names, from its .proto files or from the server with the request's own
/// address and sign-in. The call is the one that needs them, if one does.
/// </summary>
internal delegate Task<GrpcProtoSet> GrpcDescriptorLoader(ApiClientViewModel.GrpcCall? call, CancellationToken cancellationToken);
