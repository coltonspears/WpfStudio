using System.Collections.Concurrent;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The Output pane with its named outputs.
/// </summary>
public sealed class OutputWindowService : IVsOutputWindow
{
    private readonly IIdeOutput _output;
    private readonly ConcurrentDictionary<Guid, OutputPane> _panes = new();

    /// <summary>
    /// Makes the service with the outputs that Visual Studio always has.
    /// </summary>
    /// <param name="output">WpfStudio's Output pane.</param>
    public OutputWindowService(IIdeOutput output)
    {
        _output = output;
        General = Add(VSConstants.OutputWindowPaneGuid.GeneralPane_guid, "General");
        Add(VSConstants.OutputWindowPaneGuid.BuildOutputPane_guid, "Build");
        Add(VSConstants.OutputWindowPaneGuid.DebugPane_guid, "Debug");
    }

    /// <summary>
    /// The output for everything that has none of its own.
    /// </summary>
    public IVsOutputWindowPane General { get; }

    /// <summary>
    /// Every output there is now.
    /// </summary>
    internal IReadOnlyList<OutputPane> Panes => [.. _panes.Values.OrderBy(pane => pane.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <inheritdoc/>
    public int GetPane(ref Guid rguidPane, out IVsOutputWindowPane? ppPane)
    {
        ppPane = _panes.GetValueOrDefault(rguidPane);

        return ppPane is null ? VSConstants.E_INVALIDARG : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int CreatePane(ref Guid rguidPane, string pszPaneName, int fInitVisible, int fClearWithSolution)
    {
        Add(rguidPane, pszPaneName);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int DeletePane(ref Guid rguidPane)
    {
        if (!_panes.TryRemove(rguidPane, out var pane))
        {
            return VSConstants.E_INVALIDARG;
        }

        return pane.Clear();
    }

    private OutputPane Add(Guid id, string name) => _panes.GetOrAdd(id, _ => new OutputPane(_output, id, name));
}
