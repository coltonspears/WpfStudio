using Microsoft.VisualStudio.Extensibility.Hosting;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.NewModel.Documents;

/// <summary>
/// The Output pane for extensions.
/// </summary>
/// <param name="output">WpfStudio's pane.</param>
internal sealed class OutputFeatures(IIdeOutput output) : IOutputServices
{
    /// <inheritdoc/>
    public void Write(string channel, string text) => output.Write(channel, text);
}
