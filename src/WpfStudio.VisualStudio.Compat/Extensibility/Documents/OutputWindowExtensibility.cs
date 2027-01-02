using Microsoft.VisualStudio.Extensibility.Hosting;

namespace Microsoft.VisualStudio.Extensibility.Documents;

/// <summary>
/// The Output window.
/// </summary>
public sealed class OutputWindowExtensibility : ExtensibilityPoint
{
    private readonly IOutputServices _output;

    internal OutputWindowExtensibility(IOutputServices output)
    {
        _output = output;
    }

    public Task<OutputChannel> CreateOutputChannelAsync(string displayName, CancellationToken cancellationToken) => Task.FromResult(new OutputChannel(displayName, _output));
}
