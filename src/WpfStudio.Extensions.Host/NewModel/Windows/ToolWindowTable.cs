
namespace WpfStudio.Extensions.Host.NewModel.Windows;

/// <summary>
/// The tool windows of all extensions of the newer model.
/// </summary>
internal sealed class ToolWindowTable
{
    private readonly Dictionary<Type, ModelPane> _panes = [];

    /// <summary>
    /// Adds those of an extension.
    /// </summary>
    /// <param name="panes">The windows.</param>
    public void Add(IEnumerable<ModelPane> panes)
    {
        foreach (var pane in panes)
        {
            _panes[pane.Window.GetType()] = pane;
        }
    }

    /// <summary>
    /// Finds one by its class.
    /// </summary>
    /// <param name="toolWindow">The class.</param>
    /// <exception cref="InvalidOperationException">No extension has added it.</exception>
    public ModelPane Get(Type toolWindow) =>
        Find(toolWindow) ?? throw new InvalidOperationException($"{toolWindow.Name} isn't marked with VisualStudioContribution.");

    /// <summary>
    /// Finds one by its class. Null when no extension has added it.
    /// </summary>
    /// <param name="toolWindow">The class.</param>
    public ModelPane? Find(Type toolWindow) => _panes.GetValueOrDefault(toolWindow);
}
