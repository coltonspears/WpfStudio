using WpfStudio.Bridge.Agents;
using WpfStudio.Bridge.Xaml;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Tests.Studio;

/// <summary>
/// What WpfStudio can do beyond Visual Studio, as far as the tests need it.
/// </summary>
internal sealed class RecordingFeatures : IXamlPreviews, IAgentTools
{
    /// <summary>
    /// The tools that extensions offer now.
    /// </summary>
    public List<AgentTool> Tools { get; } = [];

    public Task<XamlPreview> DrawAsync(XamlPreviewRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new XamlPreview([1, 2, 3], 300, 200, [], []));

    public IDisposable Add(AgentTool tool)
    {
        Tools.Add(tool);

        return new OnDispose(() => Tools.Remove(tool));
    }
}
