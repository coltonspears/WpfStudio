using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The name under which extensions ask for the service VsInvisibleEditorManager.
/// </summary>
[Support(ApiSupport.Unsupported, "Extensions can't edit a file without opening it.")]
public interface SVsInvisibleEditorManager
{
}
